using IIPL.Application.Abstractions;
using IIPL.Application.Organization;
using IIPL.Application.ProjectMonitoring;
using IIPL.Application.Projects;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IIPL.Application.Workload;

public sealed record WorkloadFilter(int? DepartmentId = null);

public sealed record WorkloadEmployeeDto(
    int EmployeeId, string Code, string Name, string Department, EmploymentStatus Status, int ActiveProjects, int ActiveModules, int CriticalModules,
    int OpenTasks, int OverdueTasks, int BlockedTasks, decimal RemainingHours, int OpenTasksWithoutEstimate, decimal HoursLast30Days, WorkloadLevel Level,
    decimal LoadRatio, IReadOnlyList<string> Flags);

public sealed record WorkloadGroupsDto(int TooManyProjects, int MultipleModules, int ExcessivePending, int WithoutAssignments, int HandlingCritical,
    int NeedsReassignment, int SingleOwnerModules, int UnevenDepartments);

public sealed record WorkloadAnalyticsDto(
    DateTime GeneratedAtUtc, WorkloadOptions Limits, WorkloadFilter Filter, WorkloadGroupsDto Groups, IReadOnlyList<WorkloadEmployeeDto> Employees,
    IReadOnlyList<DepartmentDistribution> Departments, IReadOnlyList<SingleOwnerModule> SingleOwnerModules, IReadOnlyList<string> Insights,
    IReadOnlyList<LookupItem> DepartmentOptions);

public interface IWorkloadService
{
    Task<Result<WorkloadAnalyticsDto>> AnalyzeAsync(WorkloadFilter filter, CancellationToken cancellationToken = default);
}

/// <summary>
/// Workload analytics (Phase 2, Step 9) for the employees the caller may monitor (Projects.ViewEmployeeWorkReports / ViewAllEmployeeTasks).
/// Uses project memberships, module memberships, task assignments and estimates, and self-reported work updates. Attendance is never used.
/// </summary>
public sealed class WorkloadService(
    IApplicationDbContext db, IProjectAccessService access, IDataScopeService dataScope, IOptions<WorkloadOptions> options, TimeProvider clock)
    : IWorkloadService
{
    internal static readonly Error NoAccess = Error.Forbidden("Workload.Forbidden", "You are not allowed to view employee workload.");

    public async Task<Result<WorkloadAnalyticsDto>> AnalyzeAsync(WorkloadFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (await EmployeeScope.InScopeAsync(db, access, dataScope, cancellationToken) is not { } scope)
        {
            return NoAccess;
        }

        var departmentOptions = await scope.AsNoTracking().Select(e => new { e.DepartmentId, e.Department!.Name }).Distinct()
            .OrderBy(d => d.Name).Select(d => new LookupItem(d.DepartmentId, d.Name)).ToListAsync(cancellationToken);
        if (filter.DepartmentId is { } departmentId)
        {
            scope = scope.Where(e => e.DepartmentId == departmentId);
        }

        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var limits = options.Value;
        var inputs = await LoadAsync(db, scope, today, cancellationToken);
        var ids = inputs.Select(i => i.EmployeeId).ToList();
        var visible = (await access.VisibleProjectsAsync(cancellationToken)).Select(p => p.Id);
        var single = await SingleOwnerModulesAsync(db, visible, ids, cancellationToken);
        var analysis = WorkloadRules.Analyze(inputs, single, limits);

        int Count(params WorkloadFlag[] flags) => analysis.Employees.Count(r => r.Flags.Any(flags.Contains));
        var groups = new WorkloadGroupsDto(Count(WorkloadFlag.TooManyProjects), Count(WorkloadFlag.MultipleModules),
            Count(WorkloadFlag.ExcessiveOpenTasks, WorkloadFlag.ExcessivePendingHours), Count(WorkloadFlag.NoAssignments),
            Count(WorkloadFlag.HandlesCriticalModules), Count(WorkloadFlag.NeedsReassignment), single.Count, analysis.Departments.Count(d => d.IsUneven));
        var rows = analysis.Employees.Select(r => new WorkloadEmployeeDto(r.Employee.EmployeeId, r.Employee.Code, r.Employee.Name, r.Employee.Department,
            r.Employee.Status, r.Employee.ActiveProjects, r.Employee.ActiveModules, r.Employee.CriticalModules, r.Employee.OpenTasks, r.Employee.OverdueTasks,
            r.Employee.BlockedTasks, r.Employee.RemainingHours, r.Employee.OpenTasksWithoutEstimate, r.Employee.HoursLast30Days, r.Level, r.LoadRatio,
            [.. r.Flags.Select(WorkloadRules.Label)])).ToList();
        return new WorkloadAnalyticsDto(clock.GetUtcNow().UtcDateTime, limits, filter, groups, rows, analysis.Departments, single, analysis.Insights,
            departmentOptions);
    }

    /// <summary>Current workload of the given employees (exited employees only while they still hold project work).</summary>
    internal static async Task<List<WorkloadEmployeeInput>> LoadAsync(IApplicationDbContext db, IQueryable<Employee> employees, DateOnly today,
        CancellationToken cancellationToken)
    {
        var people = await employees.AsNoTracking()
            .Where(e => e.Status != EmploymentStatus.Exited
                || db.ProjectMembers.Any(m => m.EmployeeId == e.Id && m.ReleasedOn == null)
                || db.TaskAssignments.Any(a => a.EmployeeId == e.Id && a.ReleasedOn == null))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).Take(2000)
            .Select(e => new { e.Id, e.EmployeeCode, Name = e.FirstName + " " + e.LastName, e.DepartmentId, Department = e.Department!.Name, e.Status })
            .ToListAsync(cancellationToken);
        var ids = people.Select(e => e.Id).ToList();

        var projects = await db.ProjectMembers.AsNoTracking()
            .Where(m => ids.Contains(m.EmployeeId) && m.ReleasedOn == null && !m.Project!.IsArchived
                && m.Project.Status != ProjectStatus.Completed && m.Project.Status != ProjectStatus.Cancelled)
            .GroupBy(m => m.EmployeeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var modules = await db.ModuleMembers.AsNoTracking()
            .Where(m => ids.Contains(m.EmployeeId) && m.ReleasedOn == null && !m.Module!.Project!.IsArchived
                && m.Module.Status != ModuleStatus.Completed && m.Module.Status != ModuleStatus.Cancelled)
            .Select(m => new { m.EmployeeId, m.Module!.IsCritical }).ToListAsync(cancellationToken);
        var tasks = await db.TaskAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && a.ReleasedOn == null && !a.Task!.Project!.IsArchived)
            .Select(a => new { a.EmployeeId, Task = new MonitoredTask(a.Task!.Status, a.Task.ProgressPercent, a.Task.EstimatedHours, a.Task.DueDate) })
            .ToListAsync(cancellationToken);
        var since = today.AddDays(-29);
        var hours = await db.EmployeeWorkUpdates.AsNoTracking().Where(w => ids.Contains(w.EmployeeId) && w.WorkDate >= since && w.WorkDate <= today)
            .GroupBy(w => w.EmployeeId).Select(g => new { g.Key, Hours = g.Sum(w => w.HoursSpent) })
            .ToDictionaryAsync(x => x.Key, x => x.Hours, cancellationToken);

        return [.. people.Select(e =>
        {
            var mine = tasks.Where(t => t.EmployeeId == e.Id).Select(t => t.Task).ToList();
            var totals = WorkloadCalculator.Totals(mine, today);
            var load = WorkloadCalculator.Workload(mine);
            return new WorkloadEmployeeInput(e.Id, e.EmployeeCode, e.Name, e.DepartmentId, e.Department, e.Status, projects.GetValueOrDefault(e.Id),
                modules.Count(m => m.EmployeeId == e.Id), modules.Count(m => m.EmployeeId == e.Id && m.IsCritical), totals.Open, totals.Overdue,
                totals.Blocked, load.RemainingHours, load.OpenTasksWithoutEstimate, hours.GetValueOrDefault(e.Id));
        })];
    }

    /// <summary>Open modules of the visible projects with exactly one active member, where that member is in the caller's employee scope.</summary>
    internal static async Task<List<SingleOwnerModule>> SingleOwnerModulesAsync(IApplicationDbContext db, IQueryable<int> visibleProjectIds,
        IReadOnlyCollection<int> employeeIds, CancellationToken cancellationToken)
    {
        var rows = await db.ModuleMembers.AsNoTracking()
            .Where(m => m.ReleasedOn == null && visibleProjectIds.Contains(m.Module!.ProjectId) && !m.Module.Project!.IsArchived
                && m.Module.Status != ModuleStatus.Completed && m.Module.Status != ModuleStatus.Cancelled
                && db.ModuleMembers.Count(x => x.ModuleId == m.ModuleId && x.ReleasedOn == null) == 1)
            .Select(m => new
            {
                m.ModuleId, m.Module!.ProjectId, ProjectCode = m.Module.Project!.Code, m.Module.Name, m.Module.IsCritical, m.EmployeeId,
                Employee = m.Employee!.FirstName + " " + m.Employee.LastName,
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Where(r => employeeIds.Contains(r.EmployeeId)).OrderBy(r => r.ProjectCode).ThenBy(r => r.Name)
            .Select(r => new SingleOwnerModule(r.ModuleId, r.ProjectId, r.ProjectCode, r.Name, r.IsCritical, r.EmployeeId, r.Employee))];
    }
}
