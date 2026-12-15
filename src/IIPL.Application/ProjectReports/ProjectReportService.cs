using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Organization;
using IIPL.Application.ProjectMonitoring;
using IIPL.Application.Projects;
using IIPL.Application.Workload;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using K = IIPL.Application.ProjectReports.ReportValueKind;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.ProjectReports;

public sealed record ReportFilterOptions(IReadOnlyList<LookupItem> Projects, IReadOnlyList<LookupItem> Departments, IReadOnlyList<LookupItem> Employees);

public interface IProjectReportService
{
    /// <summary>The reports the caller may run (Forbidden when none).</summary>
    Task<Result<IReadOnlyList<ProjectReportDefinition>>> ListAsync(CancellationToken cancellationToken = default);

    Task<Result<ReportFilterOptions>> FilterOptionsAsync(ProjectReportKind kind, CancellationToken cancellationToken = default);

    Task<Result<ReportTable>> RunAsync(ProjectReportKind kind, ProjectReportFilter filter, CancellationToken cancellationToken = default);
}

/// <summary>
/// The nine project reports (Phase 2, Step 9). Project reports need Projects.ViewReports and cover the projects the caller can see;
/// employee reports need Projects.ViewEmployeeWorkReports (attendance data scope) or Projects.ViewAllEmployeeTasks. Hours are task
/// estimates or self-reported work updates; attendance time is never used.
/// </summary>
public sealed class ProjectReportService(
    IApplicationDbContext db, IProjectAccessService access, IDataScopeService dataScope, IOptions<WorkloadOptions> workloadOptions, TimeProvider clock)
    : IProjectReportService
{
    public const int MaxRows = 5000;
    private const string HoursNote = "Recorded hours are self-reported in work updates. They are not attendance time and do not measure productivity.";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Error NoAccess = Error.Forbidden("Reports.Forbidden", "You are not allowed to view project reports.");
    private static readonly Error NoReportAccess = Error.Forbidden("Reports.Forbidden", "You are not allowed to run this report.");

    private sealed record Scope(IQueryable<Project> Projects, IQueryable<Employee>? Employees, bool CanViewProjectReports);

    private sealed record Section(List<ReportColumn> Columns, List<IReadOnlyList<object?>> Rows, List<string> Notes);

    private sealed record TaskRow(int Id, int ProjectId, string ProjectCode, int ModuleId, string Module, int Number, string Title, ProjectTaskStatus Status,
        ProjectPriority Priority, byte Progress, decimal? Estimate, DateOnly? Due, DateTime? CompletedAtUtc, string? BlockedReason)
    {
        public string Key => ProjectCode + "-" + Number.ToString(Inv);

        public DateOnly? CompletedOn => CompletedAtUtc is { } c ? IndiaTime.DateOf(c) : null;

        public bool IsOpen => WorkloadCalculator.IsOpen(Status);

        public MonitoredTask Monitored => new(Status, Progress, Estimate, Due);
    }

    private sealed record MemberRow(int ProjectId, string ProjectCode, string ProjectName, ProjectStatus ProjectStatus, int EmployeeId, string EmployeeCode,
        string Name, string Department, EmploymentStatus EmployeeStatus, ProjectMemberRole Role, string? Responsibility, DateOnly AssignedOn, DateOnly? ReleasedOn);

    // ---------------------------------------------------------------- catalogue and options

    public async Task<Result<IReadOnlyList<ProjectReportDefinition>>> ListAsync(CancellationToken cancellationToken = default)
    {
        var scope = await ScopeAsync(cancellationToken);
        var allowed = ProjectReportCatalog.All.Where(d => Allowed(d, scope)).ToList();
        return allowed.Count == 0 ? NoAccess : allowed;
    }

    public async Task<Result<ReportFilterOptions>> FilterOptionsAsync(ProjectReportKind kind, CancellationToken cancellationToken = default)
    {
        var definition = ProjectReportCatalog.Get(kind);
        var scope = await ScopeAsync(cancellationToken);
        if (!Allowed(definition, scope))
        {
            return NoReportAccess;
        }

        var projects = await scope.Projects.AsNoTracking().OrderBy(p => p.Name).Select(p => new LookupItem(p.Id, p.Code + " · " + p.Name))
            .ToListAsync(cancellationToken);
        var visibleIds = scope.Projects.Select(p => p.Id);
        var people = definition.Audience == ReportAudience.Employees
            ? scope.Employees!
            : db.Employees.Where(e => db.ProjectMembers.Any(m => m.EmployeeId == e.Id && visibleIds.Contains(m.ProjectId)));
        var employees = await people.AsNoTracking().OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new LookupItem(e.Id, e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")")).Take(1000).ToListAsync(cancellationToken);
        var departments = definition.Audience == ReportAudience.Employees
            ? await scope.Employees!.AsNoTracking().Select(e => new { e.DepartmentId, e.Department!.Name }).Distinct().OrderBy(d => d.Name)
                .Select(d => new LookupItem(d.DepartmentId, d.Name)).ToListAsync(cancellationToken)
            : await db.Departments.AsNoTracking().Where(d => d.IsActive || scope.Projects.Any(p => p.DepartmentId == d.Id)).OrderBy(d => d.Name)
                .Select(d => new LookupItem(d.Id, d.Name)).ToListAsync(cancellationToken);
        return new ReportFilterOptions(projects, departments, employees);
    }

    // ---------------------------------------------------------------- run

    public async Task<Result<ReportTable>> RunAsync(ProjectReportKind kind, ProjectReportFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var definition = ProjectReportCatalog.Get(kind);
        var scope = await ScopeAsync(cancellationToken);
        if (!Allowed(definition, scope))
        {
            return NoReportAccess;
        }

        var today = Today();
        var (from, to) = definition.Supports(ReportFilters.DateRange)
            ? ReportCalculations.Period(filter.From, filter.To, definition.DefaultDays, today)
            : (null, null);
        if (from > to)
        {
            return Error.Validation("Reports.Period", "The start date must be on or before the end date.");
        }

        if (from is { } f && to is { } t && t.DayNumber - f.DayNumber > 731)
        {
            return Error.Validation("Reports.Period", "Choose a period of at most two years.");
        }

        var projects = scope.Projects;
        if (definition.Supports(ReportFilters.Project) && filter.ProjectId is { } projectId)
        {
            if (!await projects.AnyAsync(p => p.Id == projectId, cancellationToken))
            {
                return await db.Projects.AnyAsync(p => p.Id == projectId, cancellationToken)
                    ? CommonErrors.OutOfScope
                    : CommonErrors.NotFound(nameof(Project), projectId);
            }

            projects = projects.Where(p => p.Id == projectId);
        }

        var employees = scope.Employees ?? db.Employees;
        var employeeFiltered = false;
        if (definition.Supports(ReportFilters.Employee) && filter.EmployeeId is { } employeeId)
        {
            if (!await employees.AnyAsync(e => e.Id == employeeId, cancellationToken))
            {
                return await db.Employees.AnyAsync(e => e.Id == employeeId, cancellationToken)
                    ? CommonErrors.OutOfScope
                    : CommonErrors.NotFound(nameof(Employee), employeeId);
            }

            employees = employees.Where(e => e.Id == employeeId);
            employeeFiltered = true;
        }

        if (definition.Supports(ReportFilters.Department) && filter.DepartmentId is { } departmentId)
        {
            if (definition.DepartmentMeaning?.Contains("project", StringComparison.Ordinal) == true)
            {
                projects = projects.Where(p => p.DepartmentId == departmentId);
            }
            else
            {
                employees = employees.Where(e => e.DepartmentId == departmentId);
            }
        }

        var section = kind switch
        {
            ProjectReportKind.ProjectEmployees => await MembershipReportAsync(projects, employees, from, to, byEmployee: false, cancellationToken),
            ProjectReportKind.EmployeeProjects => await MembershipReportAsync(projects, employees, from, to, byEmployee: true, cancellationToken),
            ProjectReportKind.ModuleProgress => await ModuleProgressAsync(projects, today, cancellationToken),
            ProjectReportKind.TaskCompletion => await TaskCompletionAsync(projects, employeeFiltered ? employees : null, from, to, today, cancellationToken),
            ProjectReportKind.DelayedTasks => await DelayedTasksAsync(projects, employeeFiltered ? employees : null, from, to, today, cancellationToken),
            ProjectReportKind.EmployeeWorkload => await EmployeeWorkloadAsync(employees, today, cancellationToken),
            ProjectReportKind.ProjectDependencies => await DependenciesAsync(projects, cancellationToken),
            ProjectReportKind.EmployeeContribution => await ContributionAsync(projects, employees, from, to, cancellationToken),
            ProjectReportKind.ProjectCompletion => await ProjectCompletionAsync(projects, today, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var rows = section.Rows;
        var notes = section.Notes;
        if (rows.Count > MaxRows)
        {
            notes.Insert(0, $"Only the first {MaxRows} rows are shown. Narrow the filters to see the rest.");
            rows = [.. rows.Take(MaxRows)];
        }

        var summary = await SummaryAsync(definition, filter, from, to, cancellationToken);
        return new ReportTable(definition.Title, definition.Description, summary, section.Columns, rows, notes, clock.GetUtcNow().UtcDateTime);
    }

    // ---------------------------------------------------------------- 1 and 2: project-wise employee / employee-wise project

    private async Task<Section> MembershipReportAsync(
        IQueryable<Project> projects, IQueryable<Employee> employees, DateOnly? from, DateOnly? to, bool byEmployee, CancellationToken ct)
    {
        var projectIdQuery = projects.Select(p => p.Id);
        var employeeIdQuery = employees.Select(e => e.Id);
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(m => projectIdQuery.Contains(m.ProjectId) && employeeIdQuery.Contains(m.EmployeeId))
            .Select(m => new MemberRow(m.ProjectId, m.Project!.Code, m.Project.Name, m.Project.Status, m.EmployeeId, m.Employee!.EmployeeCode,
                m.Employee.FirstName + " " + m.Employee.LastName, m.Employee.Department!.Name, m.Employee.Status, m.Role, m.Responsibility,
                m.AssignedOn, m.ReleasedOn))
            .Take(MaxRows + 1).ToListAsync(ct);
        var projectIds = members.Select(m => m.ProjectId).Distinct().ToList();
        var employeeIds = members.Select(m => m.EmployeeId).Distinct().ToList();
        var modules = await db.ModuleMembers.AsNoTracking()
            .Where(mm => mm.ReleasedOn == null && employeeIds.Contains(mm.EmployeeId) && projectIds.Contains(mm.Module!.ProjectId))
            .Select(mm => new { mm.EmployeeId, mm.Module!.ProjectId, mm.Module.Name, mm.IsModuleLead }).ToListAsync(ct);
        var tasks = await TasksAsync(db.ProjectTasks.Where(t => projectIds.Contains(t.ProjectId)), ct);
        var assignments = await db.TaskAssignments.AsNoTracking()
            .Where(a => a.ReleasedOn == null && employeeIds.Contains(a.EmployeeId) && projectIds.Contains(a.Task!.ProjectId))
            .Select(a => new { a.EmployeeId, a.TaskId }).ToListAsync(ct);
        var hours = await HoursAsync(employeeIds, projectIds, from, to, ct);
        var today = Today();

        IReadOnlyList<object?> Row(MemberRow m)
        {
            var mine = assignments.Where(a => a.EmployeeId == m.EmployeeId).Select(a => a.TaskId).ToHashSet();
            var myTasks = tasks.Where(t => t.ProjectId == m.ProjectId && mine.Contains(t.Id)).Select(t => t.Monitored).ToList();
            var totals = WorkloadCalculator.Totals(myTasks, today);
            var moduleNames = string.Join(", ", modules.Where(x => x.EmployeeId == m.EmployeeId && x.ProjectId == m.ProjectId)
                .OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name + (x.IsModuleLead ? " (lead)" : string.Empty)));
            var recorded = hours.GetValueOrDefault((m.EmployeeId, m.ProjectId));
            if (byEmployee)
            {
                return [m.EmployeeCode, m.Name, m.Department, m.EmployeeStatus.ToString(), m.ProjectCode + " · " + m.ProjectName, ProjectLabels.Of(m.ProjectStatus),
                    m.Role.ToString(), m.AssignedOn, m.ReleasedOn, moduleNames, totals.Open, totals.Completed,
                    WorkloadCalculator.Progress(tasks.Where(t => t.ProjectId == m.ProjectId).Select(t => t.Monitored)) ?? 0, recorded];
            }

            return [m.ProjectCode + " · " + m.ProjectName, m.EmployeeCode, m.Name, m.Department, m.Role.ToString(), m.Responsibility, m.AssignedOn,
                m.ReleasedOn, moduleNames, totals.Open, totals.Completed, totals.Overdue, WorkloadCalculator.Workload(myTasks).RemainingHours, recorded];
        }

        var hoursHeader = from is null ? "Recorded hours, all time (self-reported)" : "Recorded hours in period (self-reported)";
        if (byEmployee)
        {
            var ordered = members.OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => m.ReleasedOn is not null).ThenBy(m => m.ProjectCode, StringComparer.Ordinal);
            return new([new("Employee code"), new("Employee"), new("Department"), new("Employee status"), new("Project"), new("Project status"), new("Role"),
                    new("Assigned on", K.Date), new("Released on", K.Date), new("Modules"), new("Open tasks", K.Count), new("Completed tasks", K.Count),
                    new("Project progress", K.Percent), new(hoursHeader, K.Hours)],
                [.. ordered.Select(Row)], [HoursNote]);
        }

        var byProject = members.OrderBy(m => m.ProjectCode, StringComparer.Ordinal).ThenBy(m => m.ReleasedOn is not null).ThenBy(m => m.Name, StringComparer.Ordinal);
        return new([new("Project"), new("Employee code"), new("Employee"), new("Department"), new("Role"), new("Responsibility"), new("Assigned on", K.Date),
                new("Released on", K.Date), new("Modules"), new("Open tasks", K.Count), new("Completed tasks", K.Count), new("Overdue tasks", K.Count),
                new("Estimated hours left", K.Hours), new(hoursHeader, K.Hours)],
            [.. byProject.Select(Row)],
            [HoursNote, "Task counts include only the employee's current task assignments in that project."]);
    }

    // ---------------------------------------------------------------- 3: module-wise progress

    private async Task<Section> ModuleProgressAsync(IQueryable<Project> projects, DateOnly today, CancellationToken ct)
    {
        var projectIds = projects.Select(p => p.Id);
        var modules = await db.ProjectModules.AsNoTracking().Where(m => projectIds.Contains(m.ProjectId))
            .OrderBy(m => m.Project!.Code).ThenBy(m => m.SortOrder).ThenBy(m => m.Name)
            .Select(m => new
            {
                m.Id, ProjectCode = m.Project!.Code, m.Name, m.Status, m.IsCritical, m.StartDate, m.DueDate, m.CompletedOn,
                Members = db.ModuleMembers.Count(x => x.ModuleId == m.Id && x.ReleasedOn == null),
                Lead = db.ModuleMembers.Where(x => x.ModuleId == m.Id && x.ReleasedOn == null && x.IsModuleLead)
                    .Select(x => x.Employee!.FirstName + " " + x.Employee.LastName).FirstOrDefault(),
            })
            .Take(MaxRows + 1).ToListAsync(ct);
        var ids = modules.Select(m => m.Id).ToList();
        var tasks = await TasksAsync(db.ProjectTasks.Where(t => ids.Contains(t.ModuleId)), ct);
        var rows = modules.Select(m =>
        {
            var mine = tasks.Where(t => t.ModuleId == m.Id).Select(t => t.Monitored).ToList();
            var totals = WorkloadCalculator.Totals(mine, today);
            var open = m.Status is not (ModuleStatus.Completed or ModuleStatus.Cancelled);
            var progress = m.Status == ModuleStatus.Completed ? 100 : WorkloadCalculator.Progress(mine) ?? 0;
            return (IReadOnlyList<object?>)[m.ProjectCode, m.Name, ProjectLabels.Of(m.Status), m.IsCritical, m.Lead, m.Members, m.StartDate, m.DueDate,
                m.CompletedOn, totals.Total - totals.Cancelled, totals.Completed, totals.Open, totals.Overdue, totals.Blocked, progress,
                open && m.DueDate < today];
        }).ToList();
        return new([new("Project"), new("Module"), new("Status"), new("Critical", K.YesNo), new("Lead"), new("Members", K.Count), new("Start", K.Date),
                new("Due", K.Date), new("Completed on", K.Date), new("Tasks", K.Count), new("Completed", K.Count), new("Open", K.Count),
                new("Overdue", K.Count), new("Blocked", K.Count), new("Progress", K.Percent), new("Past due date", K.YesNo)],
            rows, ["Progress is weighted by task estimates (a task without an estimate counts as 1 hour); cancelled tasks are left out."]);
    }

    // ---------------------------------------------------------------- 4: task completion

    private async Task<Section> TaskCompletionAsync(
        IQueryable<Project> projects, IQueryable<Employee>? assignees, DateOnly? from, DateOnly? to, DateOnly today, CancellationToken ct)
    {
        var projectIds = projects.Select(p => p.Id);
        var query = CompletedBetween(db.ProjectTasks.Where(t => projectIds.Contains(t.ProjectId) && t.Status == ProjectTaskStatus.Completed), from, to);
        query = AssignedTo(query, assignees);

        var tasks = (await TasksAsync(query, ct)).Where(t => t.CompletedOn is { } c && ReportCalculations.InPeriod(c, from, to))
            .OrderByDescending(t => t.CompletedAtUtc).ToList();
        var ids = tasks.Select(t => t.Id).ToList();
        var names = await AssigneeNamesAsync(ids, ct);
        var hours = await TaskHoursAsync(ids, ct);
        var withDue = tasks.Count(t => t.Due is not null);
        var onTime = tasks.Count(t => ReportCalculations.OnTime(t.Due, t.CompletedOn) == true);
        var rows = tasks.Select(t => (IReadOnlyList<object?>)[t.ProjectCode, t.Module, t.Key, t.Title, t.Priority.ToString(), names.GetValueOrDefault(t.Id),
            t.Due, t.CompletedOn, ReportCalculations.OnTime(t.Due, t.CompletedOn), ReportCalculations.DaysLate(t.Due, t.CompletedOn, false, today),
            t.Estimate, hours.GetValueOrDefault(t.Id)]).ToList();
        var summary = $"{tasks.Count} task(s) completed"
            + (withDue > 0 ? $"; {onTime} of {withDue} with a due date were finished on time ({ReportCalculations.Percent(onTime, withDue)}%)." : ".");
        return new([new("Project"), new("Module"), new("Task"), new("Title"), new("Priority"), new("Assignees"), new("Due", K.Date), new("Completed on", K.Date),
                new("On time", K.YesNo), new("Days late", K.Count), new("Estimated hours", K.Hours), new("Recorded hours (self-reported)", K.Hours)],
            rows, [summary, HoursNote]);
    }

    // ---------------------------------------------------------------- 5: delayed tasks

    private async Task<Section> DelayedTasksAsync(
        IQueryable<Project> projects, IQueryable<Employee>? assignees, DateOnly? from, DateOnly? to, DateOnly today, CancellationToken ct)
    {
        var projectIds = projects.Select(p => p.Id);
        var query = db.ProjectTasks.Where(t => projectIds.Contains(t.ProjectId) && t.DueDate != null && t.Status != ProjectTaskStatus.Cancelled
            && ((t.Status != ProjectTaskStatus.Completed && t.DueDate < today) || (t.Status == ProjectTaskStatus.Completed && t.CompletedAtUtc != null)));
        query = AssignedTo(query, assignees);

        var tasks = (await TasksAsync(query, ct))
            .Select(t => (Task: t, Late: ReportCalculations.DaysLate(t.Due, t.IsOpen ? null : t.CompletedOn, t.IsOpen, today)))
            .Where(x => x.Late is not null && (x.Task.IsOpen || ReportCalculations.InPeriod(x.Task.CompletedOn!.Value, from, to)))
            .OrderByDescending(x => x.Task.IsOpen).ThenByDescending(x => x.Late).ToList();
        var names = await AssigneeNamesAsync([.. tasks.Select(x => x.Task.Id)], ct);
        var rows = tasks.Select(x => (IReadOnlyList<object?>)[x.Task.ProjectCode, x.Task.Module, x.Task.Key, x.Task.Title, names.GetValueOrDefault(x.Task.Id),
            ProjectLabels.Of(x.Task.Status), x.Task.Priority.ToString(), x.Task.Due, x.Task.IsOpen ? null : x.Task.CompletedOn, x.Late,
            (int)x.Task.Progress, x.Task.IsOpen ? "Open, overdue" : "Completed late", x.Task.BlockedReason]).ToList();
        var open = tasks.Count(x => x.Task.IsOpen);
        return new([new("Project"), new("Module"), new("Task"), new("Title"), new("Assignees"), new("Status"), new("Priority"), new("Due", K.Date),
                new("Completed on", K.Date), new("Days late", K.Count), new("Progress", K.Percent), new("Delay"), new("Blocked reason")],
            rows, [$"{open} open task(s) are past their due date; {tasks.Count - open} task(s) were completed after it."]);
    }

    // ---------------------------------------------------------------- 6: employee workload

    private async Task<Section> EmployeeWorkloadAsync(IQueryable<Employee> employees, DateOnly today, CancellationToken ct)
    {
        var limits = workloadOptions.Value;
        var inputs = await WorkloadService.LoadAsync(db, employees, today, ct);
        var rows = inputs.Select(i => WorkloadRules.Evaluate(i, limits)).OrderByDescending(r => r.LoadRatio).ThenBy(r => r.Employee.Name, StringComparer.Ordinal)
            .Select(r => (IReadOnlyList<object?>)[r.Employee.Code, r.Employee.Name, r.Employee.Department, r.Employee.Status.ToString(), r.Employee.ActiveProjects,
                r.Employee.ActiveModules, r.Employee.CriticalModules, r.Employee.OpenTasks, r.Employee.OverdueTasks, r.Employee.BlockedTasks,
                r.Employee.RemainingHours, r.Employee.OpenTasksWithoutEstimate, r.Employee.HoursLast30Days,
                (int)Math.Round(r.LoadRatio * 100, MidpointRounding.AwayFromZero), r.Level.ToString(), string.Join(", ", r.Flags.Select(WorkloadRules.Label))])
            .ToList();
        return new([new("Employee code"), new("Employee"), new("Department"), new("Status"), new("Active projects", K.Count), new("Modules", K.Count),
                new("Critical modules", K.Count), new("Open tasks", K.Count), new("Overdue", K.Count), new("Blocked", K.Count),
                new("Estimated hours left", K.Hours), new("Open tasks without estimate", K.Count), new("Recorded hours, last 30 days (self-reported)", K.Hours),
                new("Load", K.Percent), new("Level"), new("Flags")],
            rows,
            [$"Limits: {limits.MaxActiveProjects} active projects, {limits.MaxOpenTasks} open tasks, {limits.MaxPendingHours.ToString("0.#", Inv)} estimated hours left. "
                + "Load is the highest of the three against its limit (100% = at the limit).", HoursNote]);
    }

    // ---------------------------------------------------------------- 7: project dependencies

    private async Task<Section> DependenciesAsync(IQueryable<Project> projects, CancellationToken ct)
    {
        var ids = projects.Select(p => p.Id);
        var codes = await projects.AsNoTracking().Select(p => new { p.Id, p.Code }).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var moduleDeps = await db.ModuleDependencies.AsNoTracking().Where(d => ids.Contains(d.ProjectId))
            .Select(d => new { d.ProjectId, d.ModuleId, d.DependsOnModuleId, d.Status, d.Note }).ToListAsync(ct);
        var moduleIds = moduleDeps.SelectMany(d => new[] { d.ModuleId, d.DependsOnModuleId }).Distinct().ToList();
        var modules = await db.ProjectModules.AsNoTracking().Where(m => moduleIds.Contains(m.Id))
            .Select(m => new { m.Id, m.Name, m.Status }).ToDictionaryAsync(m => m.Id, ct);
        var moduleOwners = (await db.ModuleMembers.AsNoTracking().Where(m => moduleIds.Contains(m.ModuleId) && m.ReleasedOn == null)
                .Select(m => new { m.ModuleId, m.IsModuleLead, Name = m.Employee!.FirstName + " " + m.Employee.LastName }).ToListAsync(ct))
            .GroupBy(m => m.ModuleId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.OrderByDescending(m => m.IsModuleLead).ThenBy(m => m.Name, StringComparer.Ordinal)
                .Select(m => m.Name + (m.IsModuleLead ? " (lead)" : string.Empty))));
        var taskDeps = await db.TaskDependencies.AsNoTracking().Where(d => ids.Contains(d.ProjectId))
            .Select(d => new { d.TaskId, d.DependsOnTaskId, d.Status, d.Note }).ToListAsync(ct);
        var taskIds = taskDeps.SelectMany(d => new[] { d.TaskId, d.DependsOnTaskId }).Distinct().ToList();
        var tasks = (await TasksAsync(db.ProjectTasks.Where(t => taskIds.Contains(t.Id)), ct)).ToDictionary(t => t.Id);
        var owners = await AssigneeNamesAsync(taskIds, ct);
        static bool ModuleOpen(ModuleStatus s) => s is not (ModuleStatus.Completed or ModuleStatus.Cancelled);

        var rows = new List<IReadOnlyList<object?>>();
        rows.AddRange(moduleDeps.Where(d => modules.ContainsKey(d.ModuleId) && modules.ContainsKey(d.DependsOnModuleId))
            .Select(d => (Dep: d, Dependent: modules[d.ModuleId], Prerequisite: modules[d.DependsOnModuleId]))
            .OrderBy(x => codes.GetValueOrDefault(x.Dep.ProjectId), StringComparer.Ordinal).ThenBy(x => x.Dependent.Name, StringComparer.Ordinal)
            .Select(x => (IReadOnlyList<object?>)[codes.GetValueOrDefault(x.Dep.ProjectId), "Module", x.Dependent.Name, ProjectLabels.Of(x.Dependent.Status),
                x.Prerequisite.Name, ProjectLabels.Of(x.Prerequisite.Status), x.Dep.Status.ToString(),
                x.Dep.Status == DependencyStatus.Approved && ModuleOpen(x.Prerequisite.Status) && ModuleOpen(x.Dependent.Status),
                moduleOwners.GetValueOrDefault(x.Dep.DependsOnModuleId), x.Dep.Note]));
        rows.AddRange(taskDeps.Where(d => tasks.ContainsKey(d.TaskId) && tasks.ContainsKey(d.DependsOnTaskId))
            .Select(d => (Dep: d, Dependent: tasks[d.TaskId], Prerequisite: tasks[d.DependsOnTaskId]))
            .OrderBy(x => x.Dependent.ProjectCode, StringComparer.Ordinal).ThenBy(x => x.Dependent.Number)
            .Select(x => (IReadOnlyList<object?>)[x.Dependent.ProjectCode, "Task", x.Dependent.Key + " " + x.Dependent.Title, ProjectLabels.Of(x.Dependent.Status),
                x.Prerequisite.Key + " " + x.Prerequisite.Title, ProjectLabels.Of(x.Prerequisite.Status), x.Dep.Status.ToString(),
                x.Dep.Status == DependencyStatus.Approved && x.Prerequisite.IsOpen && x.Dependent.IsOpen, owners.GetValueOrDefault(x.Dep.DependsOnTaskId),
                x.Dep.Note]));
        var blocking = rows.Count(r => r[7] is true);
        return new([new("Project"), new("Level"), new("Dependent (waits)"), new("Dependent status"), new("Prerequisite (waited for)"),
                new("Prerequisite status"), new("Dependency status"), new("Blocking now", K.YesNo), new("Prerequisite owners"), new("Note")],
            rows, [$"{rows.Count} dependencies, {blocking} blocking work now. Only Approved dependencies block work; Proposed ones wait for approval."]);
    }

    // ---------------------------------------------------------------- 8: employee contribution

    private async Task<Section> ContributionAsync(
        IQueryable<Project> projects, IQueryable<Employee> employees, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var projectIds = projects.Select(p => p.Id);
        var employeeIds = employees.Select(e => e.Id);
        var updates = db.EmployeeWorkUpdates.AsNoTracking().Where(w => employeeIds.Contains(w.EmployeeId) && projectIds.Contains(w.ProjectId));
        if (from is { } f)
        {
            updates = updates.Where(w => w.WorkDate >= f);
        }

        if (to is { } t)
        {
            updates = updates.Where(w => w.WorkDate <= t);
        }

        var work = await updates.Select(w => new { w.EmployeeId, w.ProjectId, w.WorkDate, w.HoursSpent, w.TaskId }).Take(50_000).ToListAsync(ct);
        var completedIds = CompletedBetween(db.ProjectTasks.Where(x => projectIds.Contains(x.ProjectId) && x.Status == ProjectTaskStatus.Completed), from, to)
            .Select(x => x.Id);
        var completed = (await db.TaskAssignments.AsNoTracking()
                .Where(a => a.ReleasedOn == null && employeeIds.Contains(a.EmployeeId) && completedIds.Contains(a.TaskId))
                .Select(a => new { a.EmployeeId, a.Task!.ProjectId, a.Task.CompletedAtUtc }).ToListAsync(ct))
            .Where(a => a.CompletedAtUtc is { } c && ReportCalculations.InPeriod(IndiaTime.DateOf(c), from, to)).ToList();
        var pairs = work.Select(w => (w.EmployeeId, w.ProjectId)).Concat(completed.Select(c => (c.EmployeeId, c.ProjectId))).Distinct().ToList();
        var personIds = pairs.Select(p => p.EmployeeId).Distinct().ToList();
        var pairProjectIds = pairs.Select(p => p.ProjectId).Distinct().ToList();
        var people = await db.Employees.AsNoTracking().Where(e => personIds.Contains(e.Id))
            .Select(e => new { e.Id, e.EmployeeCode, Name = e.FirstName + " " + e.LastName, Department = e.Department!.Name }).ToDictionaryAsync(e => e.Id, ct);
        var projectNames = await db.Projects.AsNoTracking().Where(p => pairProjectIds.Contains(p.Id))
            .Select(p => new { p.Id, Label = p.Code + " · " + p.Name }).ToDictionaryAsync(p => p.Id, p => p.Label, ct);
        var rows = pairs.Where(p => people.ContainsKey(p.EmployeeId)).Select(p =>
        {
            var mine = work.Where(w => w.EmployeeId == p.EmployeeId && w.ProjectId == p.ProjectId).ToList();
            var e = people[p.EmployeeId];
            return (IReadOnlyList<object?>)[e.EmployeeCode, e.Name, e.Department, projectNames.GetValueOrDefault(p.ProjectId), mine.Count,
                mine.Select(w => w.WorkDate).Distinct().Count(), mine.Sum(w => w.HoursSpent),
                completed.Count(c => c.EmployeeId == p.EmployeeId && c.ProjectId == p.ProjectId),
                mine.Where(w => w.TaskId != null).Select(w => w.TaskId).Distinct().Count(), mine.Count == 0 ? null : mine.Max(w => w.WorkDate)];
        }).OrderBy(r => (string?)r[1], StringComparer.Ordinal).ThenBy(r => (string?)r[3], StringComparer.Ordinal).ToList();
        return new([new("Employee code"), new("Employee"), new("Department"), new("Project"), new("Work updates", K.Count), new("Days with updates", K.Count),
                new("Recorded hours (self-reported)", K.Hours), new("Tasks completed", K.Count), new("Tasks worked on", K.Count), new("Last update", K.Date)],
            rows, [HoursNote, "Tasks completed counts completed tasks the employee is currently assigned to."]);
    }

    // ---------------------------------------------------------------- 9: project completion

    private async Task<Section> ProjectCompletionAsync(IQueryable<Project> projects, DateOnly today, CancellationToken ct)
    {
        var list = await projects.AsNoTracking().OrderBy(p => p.Code)
            .Select(p => new
            {
                p.Id, p.Code, p.Name, p.Status, p.StartDate, p.ExpectedEndDate, p.ActualEndDate,
                Manager = p.ProjectManager == null ? null : p.ProjectManager.FirstName + " " + p.ProjectManager.LastName,
                Department = p.Department == null ? null : p.Department.Name,
                Modules = db.ProjectModules.Count(m => m.ProjectId == p.Id && m.Status != ModuleStatus.Cancelled),
                ModulesDone = db.ProjectModules.Count(m => m.ProjectId == p.Id && m.Status == ModuleStatus.Completed),
            }).Take(MaxRows + 1).ToListAsync(ct);
        var ids = list.Select(p => p.Id).ToList();
        var tasks = await TasksAsync(db.ProjectTasks.Where(t => ids.Contains(t.ProjectId)), ct);
        var rows = list.Select(p =>
        {
            var mine = tasks.Where(t => t.ProjectId == p.Id).Select(t => t.Monitored).ToList();
            var totals = WorkloadCalculator.Totals(mine, today);
            var finished = p.Status is ProjectStatus.Completed or ProjectStatus.Cancelled;
            var end = p.Status == ProjectStatus.Completed ? p.ActualEndDate : null;
            return (IReadOnlyList<object?>)[p.Code, p.Name, ProjectLabels.Of(p.Status), p.Manager, p.Department, p.StartDate, p.ExpectedEndDate, p.ActualEndDate,
                p.ModulesDone, p.Modules, totals.Completed, totals.Total - totals.Cancelled,
                p.Status == ProjectStatus.Completed ? 100 : WorkloadCalculator.Progress(mine) ?? 0,
                ReportCalculations.DaysLate(p.ExpectedEndDate, end, !finished, today),
                p.Status == ProjectStatus.Completed ? ReportCalculations.OnTime(p.ExpectedEndDate, end) : null];
        }).ToList();
        return new([new("Code"), new("Project"), new("Status"), new("Manager"), new("Department"), new("Start", K.Date), new("Expected end", K.Date),
                new("Actual end", K.Date), new("Modules completed", K.Count), new("Modules", K.Count), new("Tasks completed", K.Count),
                new("Tasks (excluding cancelled)", K.Count), new("Progress", K.Percent), new("Days late", K.Count), new("Finished on time", K.YesNo)],
            rows, ["Days late: open projects past their expected end date count up to today; completed projects compare the actual end date."]);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<Scope> ScopeAsync(CancellationToken ct)
    {
        var perms = await access.GetPermissionsAsync(ct);
        var projects = await access.VisibleProjectsAsync(ct);
        var employees = await EmployeeScope.InScopeAsync(db, access, dataScope, ct);
        return new Scope(projects, employees, perms.Contains(P.ViewReports));
    }

    private static bool Allowed(ProjectReportDefinition d, Scope scope) =>
        d.Audience == ReportAudience.Employees ? scope.Employees is not null : scope.CanViewProjectReports;

    private IQueryable<ProjectTask> AssignedTo(IQueryable<ProjectTask> query, IQueryable<Employee>? assignees)
    {
        if (assignees is null)
        {
            return query;
        }

        var ids = assignees.Select(e => e.Id);
        return query.Where(t => db.TaskAssignments.Any(a => a.TaskId == t.Id && a.ReleasedOn == null && ids.Contains(a.EmployeeId)));
    }

    private async Task<IReadOnlyList<string>> SummaryAsync(ProjectReportDefinition d, ProjectReportFilter f, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var list = new List<string>();
        if (d.Supports(ReportFilters.Project) && f.ProjectId is { } p)
        {
            list.Add("Project: " + await db.Projects.Where(x => x.Id == p).Select(x => x.Code + " · " + x.Name).FirstOrDefaultAsync(ct));
        }

        if (d.Supports(ReportFilters.Department) && f.DepartmentId is { } dep)
        {
            list.Add($"Department ({d.DepartmentMeaning}): " + await db.Departments.Where(x => x.Id == dep).Select(x => x.Name).FirstOrDefaultAsync(ct));
        }

        if (d.Supports(ReportFilters.Employee) && f.EmployeeId is { } e)
        {
            list.Add("Employee: " + await db.Employees.Where(x => x.Id == e).Select(x => x.FirstName + " " + x.LastName + " (" + x.EmployeeCode + ")")
                .FirstOrDefaultAsync(ct));
        }

        if (d.Supports(ReportFilters.DateRange))
        {
            list.Add(from is null && to is null ? $"Period: all time ({d.DateMeaning})" : $"Period ({d.DateMeaning}): {Fmt(from)} – {Fmt(to)}");
        }

        if (list.Count == 0)
        {
            list.Add("All records you can see");
        }

        return list;
    }

    private static string Fmt(DateOnly? d) => d?.ToString("dd-MMM-yyyy", Inv) ?? "…";

    /// <summary>A coarse UTC window with a day of slack on each side; the exact IST date check runs in memory.</summary>
    private static IQueryable<ProjectTask> CompletedBetween(IQueryable<ProjectTask> query, DateOnly? from, DateOnly? to)
    {
        if (from is { } f)
        {
            var fromUtc = f.AddDays(-1).ToDateTime(TimeOnly.MinValue);
            query = query.Where(t => t.CompletedAtUtc >= fromUtc);
        }

        if (to is { } t)
        {
            var toUtc = t.AddDays(2).ToDateTime(TimeOnly.MinValue);
            query = query.Where(x => x.CompletedAtUtc < toUtc);
        }

        return query;
    }

    private static async Task<List<TaskRow>> TasksAsync(IQueryable<ProjectTask> query, CancellationToken ct) =>
        await query.AsNoTracking().OrderBy(t => t.Id).Take(MaxRows + 1)
            .Select(t => new TaskRow(t.Id, t.ProjectId, t.Project!.Code, t.ModuleId, t.Module!.Name, t.TaskNumber, t.Title, t.Status, t.Priority,
                t.ProgressPercent, t.EstimatedHours, t.DueDate, t.CompletedAtUtc, t.BlockedReason))
            .ToListAsync(ct);

    private async Task<Dictionary<int, string>> AssigneeNamesAsync(List<int> taskIds, CancellationToken ct) =>
        (await db.TaskAssignments.AsNoTracking().Where(a => taskIds.Contains(a.TaskId) && a.ReleasedOn == null)
            .Select(a => new { a.TaskId, a.IsPrimary, Name = a.Employee!.FirstName + " " + a.Employee.LastName }).ToListAsync(ct))
        .GroupBy(a => a.TaskId)
        .ToDictionary(g => g.Key, g => string.Join(", ", g.OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Name, StringComparer.Ordinal).Select(a => a.Name)));

    private async Task<Dictionary<int, decimal>> TaskHoursAsync(List<int> taskIds, CancellationToken ct) =>
        await db.EmployeeWorkUpdates.AsNoTracking().Where(w => w.TaskId != null && taskIds.Contains(w.TaskId.Value))
            .GroupBy(w => w.TaskId!.Value).Select(g => new { g.Key, Hours = g.Sum(w => w.HoursSpent) }).ToDictionaryAsync(x => x.Key, x => x.Hours, ct);

    private async Task<Dictionary<(int EmployeeId, int ProjectId), decimal>> HoursAsync(List<int> employeeIds, List<int> projectIds, DateOnly? from,
        DateOnly? to, CancellationToken ct)
    {
        var q = db.EmployeeWorkUpdates.AsNoTracking().Where(w => employeeIds.Contains(w.EmployeeId) && projectIds.Contains(w.ProjectId));
        if (from is { } f)
        {
            q = q.Where(w => w.WorkDate >= f);
        }

        if (to is { } t)
        {
            q = q.Where(w => w.WorkDate <= t);
        }

        return (await q.GroupBy(w => new { w.EmployeeId, w.ProjectId }).Select(g => new { g.Key.EmployeeId, g.Key.ProjectId, Hours = g.Sum(w => w.HoursSpent) })
            .ToListAsync(ct)).ToDictionary(x => (x.EmployeeId, x.ProjectId), x => x.Hours);
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
}
