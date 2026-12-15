using System.Globalization;
using IIPL.Domain.Organization;

namespace IIPL.Application.Workload;

/// <summary>Workload thresholds. Defaults live here; they can be overridden from the optional "ProjectWorkload" configuration section.</summary>
public sealed class WorkloadOptions
{
    public const string SectionName = "ProjectWorkload";

    /// <summary>More active projects than this is "too many projects".</summary>
    public int MaxActiveProjects { get; set; } = 3;

    /// <summary>More open tasks than this is excessive pending work.</summary>
    public int MaxOpenTasks { get; set; } = 10;

    /// <summary>More estimated hours left on open tasks than this is excessive pending work.</summary>
    public decimal MaxPendingHours { get; set; } = 80;

    /// <summary>A department's open-task spread is "uneven" above this coefficient of variation (standard deviation ÷ average).</summary>
    public decimal UnevenCoefficientOfVariation { get; set; } = 0.5m;
}

public enum WorkloadLevel
{
    Unassigned = 0,
    Light = 1,
    Normal = 2,
    High = 3,
    Overloaded = 4,
}

public enum WorkloadFlag
{
    TooManyProjects = 1,
    MultipleModules = 2,
    ExcessiveOpenTasks = 3,
    ExcessivePendingHours = 4,
    NoAssignments = 5,
    HandlesCriticalModules = 6,
    NeedsReassignment = 7,
}

/// <summary>One employee's current project workload. Hours are task estimates and self-reported work updates, never attendance time.</summary>
public sealed record WorkloadEmployeeInput(
    int EmployeeId, string Code, string Name, int DepartmentId, string Department, EmploymentStatus Status, int ActiveProjects, int ActiveModules,
    int CriticalModules, int OpenTasks, int OverdueTasks, int BlockedTasks, decimal RemainingHours, int OpenTasksWithoutEstimate, decimal HoursLast30Days);

public sealed record WorkloadEmployeeResult(WorkloadEmployeeInput Employee, WorkloadLevel Level, decimal LoadRatio, IReadOnlyList<WorkloadFlag> Flags);

/// <summary>An open module with exactly one active member.</summary>
public sealed record SingleOwnerModule(int ModuleId, int ProjectId, string ProjectCode, string Module, bool IsCritical, int EmployeeId, string Employee);

public sealed record DepartmentDistribution(
    int DepartmentId, string Department, int Employees, decimal AverageOpenTasks, decimal StandardDeviation, decimal CoefficientOfVariation,
    int MinOpenTasks, int MaxOpenTasks, string? Busiest, string? Lightest, decimal AverageRemainingHours, bool IsUneven);

public sealed record WorkloadAnalysis(
    IReadOnlyList<WorkloadEmployeeResult> Employees, IReadOnlyList<DepartmentDistribution> Departments, IReadOnlyList<SingleOwnerModule> SingleOwnerModules,
    IReadOnlyList<string> Insights);

/// <summary>Pure workload rules (Phase 2, Step 9).</summary>
public static class WorkloadRules
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static WorkloadEmployeeResult Evaluate(WorkloadEmployeeInput e, WorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(options);
        var flags = new List<WorkloadFlag>();
        var assigned = e.ActiveProjects + e.ActiveModules + e.OpenTasks > 0;
        if (e.ActiveProjects > options.MaxActiveProjects)
        {
            flags.Add(WorkloadFlag.TooManyProjects);
        }

        if (e.ActiveModules > 1)
        {
            flags.Add(WorkloadFlag.MultipleModules);
        }

        if (e.OpenTasks > options.MaxOpenTasks)
        {
            flags.Add(WorkloadFlag.ExcessiveOpenTasks);
        }

        if (e.RemainingHours > options.MaxPendingHours)
        {
            flags.Add(WorkloadFlag.ExcessivePendingHours);
        }

        if (!assigned && e.Status is not (EmploymentStatus.Exited or EmploymentStatus.Suspended))
        {
            flags.Add(WorkloadFlag.NoAssignments);
        }

        if (e.CriticalModules > 0)
        {
            flags.Add(WorkloadFlag.HandlesCriticalModules);
        }

        if (assigned && e.Status is EmploymentStatus.Exited or EmploymentStatus.Suspended)
        {
            flags.Add(WorkloadFlag.NeedsReassignment);
        }

        var ratio = Ratio(e, options);
        var level = !assigned ? WorkloadLevel.Unassigned
            : ratio > 1m ? WorkloadLevel.Overloaded
            : ratio >= 0.75m ? WorkloadLevel.High
            : ratio < 0.25m ? WorkloadLevel.Light
            : WorkloadLevel.Normal;
        return new WorkloadEmployeeResult(e, level, ratio, flags);
    }

    /// <summary>The highest of projects, open tasks and remaining hours against their limits (1 = at the limit).</summary>
    public static decimal Ratio(WorkloadEmployeeInput e, WorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(options);
        decimal Part(decimal value, decimal max) => max <= 0 ? 0 : value / max;
        return Math.Round(Math.Max(Part(e.ActiveProjects, options.MaxActiveProjects),
            Math.Max(Part(e.OpenTasks, options.MaxOpenTasks), Part(e.RemainingHours, options.MaxPendingHours))), 2);
    }

    /// <summary>Open-task spread per department (population standard deviation). Exited and suspended employees are left out.</summary>
    public static IReadOnlyList<DepartmentDistribution> Distribution(IEnumerable<WorkloadEmployeeInput> employees, WorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(employees);
        ArgumentNullException.ThrowIfNull(options);
        return [.. employees.Where(e => e.Status is not (EmploymentStatus.Exited or EmploymentStatus.Suspended))
            .GroupBy(e => (e.DepartmentId, e.Department))
            .Select(g =>
            {
                var list = g.ToList();
                var avg = (decimal)list.Average(e => e.OpenTasks);
                var sd = (decimal)Math.Sqrt(list.Average(e => Math.Pow(e.OpenTasks - (double)avg, 2)));
                var cv = avg == 0 ? 0 : sd / avg;
                var busiest = list.MaxBy(e => e.OpenTasks)!;
                var lightest = list.MinBy(e => e.OpenTasks)!;
                return new DepartmentDistribution(g.Key.DepartmentId, g.Key.Department, list.Count, Math.Round(avg, 2), Math.Round(sd, 2), Math.Round(cv, 2),
                    lightest.OpenTasks, busiest.OpenTasks, list.Count > 1 ? busiest.Name : null, list.Count > 1 ? lightest.Name : null,
                    Math.Round(list.Average(e => e.RemainingHours), 2), list.Count >= 2 && avg > 0 && cv > options.UnevenCoefficientOfVariation);
            })
            .OrderBy(d => d.Department, StringComparer.Ordinal)];
    }

    public static WorkloadAnalysis Analyze(IReadOnlyList<WorkloadEmployeeInput> employees, IReadOnlyList<SingleOwnerModule> singleOwnerModules, WorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(employees);
        ArgumentNullException.ThrowIfNull(singleOwnerModules);
        var results = employees.Select(e => Evaluate(e, options))
            .OrderByDescending(r => r.LoadRatio).ThenBy(r => r.Employee.Name, StringComparer.Ordinal).ToList();
        var departments = Distribution(employees, options);
        return new WorkloadAnalysis(results, departments, singleOwnerModules, Insights(results, departments, singleOwnerModules, options));
    }

    /// <summary>Plain-language findings, most important first.</summary>
    public static IReadOnlyList<string> Insights(IReadOnlyList<WorkloadEmployeeResult> results, IReadOnlyList<DepartmentDistribution> departments,
        IReadOnlyList<SingleOwnerModule> singleOwnerModules, WorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(departments);
        ArgumentNullException.ThrowIfNull(singleOwnerModules);
        ArgumentNullException.ThrowIfNull(options);
        var list = new List<string>();
        string Names(IEnumerable<WorkloadEmployeeResult> rs, Func<WorkloadEmployeeInput, string>? detail = null)
        {
            var items = rs.Select(r => detail is null ? r.Employee.Name : $"{r.Employee.Name} ({detail(r.Employee)})").ToList();
            return items.Count <= 5 ? string.Join(", ", items) : string.Join(", ", items.Take(5)) + $" and {items.Count - 5} more";
        }

        IEnumerable<WorkloadEmployeeResult> With(WorkloadFlag f) => results.Where(r => r.Flags.Contains(f));
        var reassign = With(WorkloadFlag.NeedsReassignment).ToList();
        if (reassign.Count > 0)
        {
            list.Add($"{reassign.Count} exited or suspended employee(s) still hold project work and need reassignment: {Names(reassign)}.");
        }

        var pending = results.Where(r => r.Flags.Contains(WorkloadFlag.ExcessiveOpenTasks) || r.Flags.Contains(WorkloadFlag.ExcessivePendingHours)).ToList();
        if (pending.Count > 0)
        {
            list.Add($"{pending.Count} employee(s) have more than {options.MaxOpenTasks} open tasks or over {options.MaxPendingHours.ToString("0.#", Inv)} estimated hours left: "
                + Names(pending, e => $"{e.OpenTasks} tasks, {e.RemainingHours.ToString("0.#", Inv)} h") + ".");
        }

        var projects = With(WorkloadFlag.TooManyProjects).ToList();
        if (projects.Count > 0)
        {
            list.Add($"{projects.Count} employee(s) are on more than {options.MaxActiveProjects} active projects: {Names(projects, e => e.ActiveProjects + " projects")}.");
        }

        foreach (var d in departments.Where(d => d.IsUneven))
        {
            list.Add($"Workload is uneven in {d.Department}: open tasks range from {d.MinOpenTasks} ({d.Lightest}) to {d.MaxOpenTasks} ({d.Busiest}), "
                + $"average {d.AverageOpenTasks.ToString("0.#", Inv)} (variation {d.CoefficientOfVariation.ToString("0.00", Inv)}). Consider rebalancing.");
        }

        var single = singleOwnerModules.OrderByDescending(m => m.IsCritical).ToList();
        if (single.Count > 0)
        {
            var items = single.Take(5).Select(m => $"{m.ProjectCode} {m.Module} — only {m.Employee}{(m.IsCritical ? " (critical)" : string.Empty)}");
            list.Add($"{single.Count} open module(s) depend on a single person: {string.Join("; ", items)}{(single.Count > 5 ? $"; and {single.Count - 5} more" : string.Empty)}.");
        }

        var critical = With(WorkloadFlag.HandlesCriticalModules).ToList();
        if (critical.Count > 0)
        {
            list.Add($"{critical.Count} employee(s) handle critical modules: {Names(critical, e => e.CriticalModules + " critical")}.");
        }

        var multiple = With(WorkloadFlag.MultipleModules).ToList();
        if (multiple.Count > 0)
        {
            list.Add($"{multiple.Count} employee(s) work on more than one module: {Names(multiple, e => e.ActiveModules + " modules")}.");
        }

        var idle = With(WorkloadFlag.NoAssignments).ToList();
        if (idle.Count > 0)
        {
            list.Add($"{idle.Count} employee(s) have no project, module or task assignment: {Names(idle)}.");
        }

        var noEstimate = results.Sum(r => r.Employee.OpenTasksWithoutEstimate);
        if (noEstimate > 0)
        {
            list.Add($"{noEstimate} open task assignment(s) have no estimate, so remaining hours are understated.");
        }

        if (list.Count == 0)
        {
            list.Add("No workload issues found with the current limits.");
        }

        return list;
    }

    public static string Label(WorkloadFlag flag) => flag switch
    {
        WorkloadFlag.TooManyProjects => "Too many projects",
        WorkloadFlag.MultipleModules => "Several modules",
        WorkloadFlag.ExcessiveOpenTasks => "Too many open tasks",
        WorkloadFlag.ExcessivePendingHours => "Too many hours pending",
        WorkloadFlag.NoAssignments => "No assignments",
        WorkloadFlag.HandlesCriticalModules => "Critical modules",
        WorkloadFlag.NeedsReassignment => "Needs reassignment",
        _ => flag.ToString(),
    };
}
