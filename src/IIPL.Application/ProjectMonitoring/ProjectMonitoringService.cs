using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Dependencies;
using IIPL.Application.Projects;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.ProjectMonitoring;

// ---------------------------------------------------------------- employee monitoring DTOs

public sealed record EmployeeWorkRow(
    int EmployeeId, string Code, string Name, string Department, string Designation, EmploymentStatus Status, int Projects, int Modules,
    int OpenTasks, int OverdueTasks, int BlockedTasks, decimal RemainingHours, decimal HoursLast7Days, bool NeedsReassignment);

public sealed record EmployeeInfoDto(
    int Id, string Code, string Name, string Email, string Department, string Designation, string? ReportingManager, EmploymentStatus Status,
    DateOnly DateOfJoining);

public sealed record EmployeeProjectDto(
    int ProjectId, string Code, string Name, ProjectStatus ProjectStatus, ProjectMemberRole Role, string? Responsibility, DateOnly AssignedOn,
    DateOnly? ReleasedOn, string? ReleaseReason, int? ProjectProgress);

public sealed record EmployeeModuleDto(
    int ProjectId, string ProjectCode, int ModuleId, string Name, ModuleStatus Status, string? Responsibility, bool IsModuleLead, bool IsCritical,
    DateOnly? DueDate, int? ModuleProgress, int MyOpenTasks);

public sealed record EmployeeMonitorDto(
    EmployeeInfoDto Employee, bool NeedsReassignment, IReadOnlyList<EmployeeProjectDto> CurrentProjects, IReadOnlyList<EmployeeProjectDto> PastProjects,
    IReadOnlyList<EmployeeModuleDto> Modules, TaskTotals Tasks, WorkloadFigures Workload, int? Progress,
    IReadOnlyList<TaskListItem> OpenTasks, IReadOnlyList<TaskListItem> CompletedTasks, IReadOnlyList<WorkUpdateDto> WorkUpdates,
    decimal HoursLast7Days, decimal HoursLast30Days, decimal HoursTotal,
    IReadOnlyList<EmployeeDependentWorkDto> DependentWork, int CriticalityScore);

/// <summary>Open work of the employee that other modules or tasks wait for (approved dependencies only).</summary>
public sealed record EmployeeDependentWorkDto(int ProjectId, string ProjectCode, string Label, string Status, bool IsBlocked, bool IsOverdue,
    int WaitingItems, IReadOnlyList<string> WaitingEmployees);

// ---------------------------------------------------------------- project monitoring DTOs

public sealed record ProjectMonitorRow(
    int ProjectId, string Code, string Name, ProjectStatus Status, string? Manager, int Employees, int Modules, TaskTotals Tasks, int? Progress,
    DateOnly? ExpectedEndDate, bool IsOverdue);

public sealed record ProjectEmployeeProgressDto(
    int EmployeeId, string Code, string Name, ProjectMemberRole Role, string? Responsibility, IReadOnlyList<string> Modules, TaskTotals Tasks,
    int? Progress, decimal RemainingHours, decimal HoursRecorded, EmploymentStatus Status);

public sealed record ModuleAssignmentDto(int EmployeeId, string EmployeeName, int ModuleId, string ModuleName, string? Responsibility, bool IsModuleLead,
    ModuleStatus ModuleStatus);

public sealed record ModuleProgressDto(int ModuleId, string Name, ModuleStatus Status, bool IsCritical, DateOnly? DueDate, bool IsOverdue, int Members,
    TaskTotals Tasks, int? Progress);

public sealed record ProjectMonitorDto(
    int ProjectId, string Code, string Name, ProjectStatus Status, ProjectPriority Priority, string? Manager, string? Department,
    DateOnly? StartDate, DateOnly? ExpectedEndDate, bool IsOverdue, int? Progress, TaskTotals Tasks, WorkloadFigures Workload, decimal HoursRecorded,
    IReadOnlyList<ProjectEmployeeProgressDto> Employees, IReadOnlyList<ModuleAssignmentDto> ModuleAssignments, IReadOnlyList<ModuleProgressDto> Modules,
    IReadOnlyList<TaskListItem> OverdueTasks, IReadOnlyList<TaskListItem> UpcomingDeadlines, IReadOnlyList<TaskListItem> BlockedTasks,
    int ApprovedDependencies, IReadOnlyList<BottleneckDto> Bottlenecks, IReadOnlyList<CriticalEmployeeDto> CriticalEmployees,
    IReadOnlyList<SingleOwnerModuleDto> SingleOwnerModules);

// ---------------------------------------------------------------- dashboard DTOs

public sealed record ProjectCounts(int Total, int Active, int Planning, int InProgress, int OnHold, int Blocked, int Completed, int Cancelled);

public sealed record EmployeeCounts(int InScope, int Assigned, int WithoutAssignment, int MultipleProjects, int MultipleModules, int WithOverdueTasks);

public sealed record ProjectDashboardSummary(
    ProjectCounts Projects, EmployeeCounts Employees, TaskTotals Tasks, int? OverallProgress, int? ProjectCompletionPercent,
    int? ModuleCompletionPercent, int Modules, int ModulesCompleted, DateOnly Today);

public sealed record ProjectProgressPoint(int ProjectId, string Code, string Name, ProjectStatus Status, int? Progress, int OpenTasks, int Overdue);

public sealed record EmployeeLoadPoint(int EmployeeId, string Name, int Projects, int OpenTasks, int Overdue, decimal RemainingHours,
    int CompletedLast30Days, decimal HoursLast30Days);

public interface IProjectMonitoringService
{
    /// <summary>Employees the caller may monitor, with their current project workload.</summary>
    Task<Result<IReadOnlyList<EmployeeWorkRow>>> ListEmployeesAsync(string? search, CancellationToken cancellationToken = default);

    Task<Result<EmployeeMonitorDto>> GetEmployeeAsync(int employeeId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ProjectMonitorRow>>> ListProjectsAsync(bool includeClosed, CancellationToken cancellationToken = default);

    Task<Result<ProjectMonitorDto>> GetProjectAsync(int projectId, CancellationToken cancellationToken = default);

    Task<Result<ProjectDashboardSummary>> GetSummaryAsync(CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ProjectProgressPoint>>> GetProjectProgressAsync(CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<EmployeeLoadPoint>>> GetEmployeeLoadAsync(int take, CancellationToken cancellationToken = default);
}

/// <summary>
/// Employee and project monitoring (Phase 2, Step 6). Read-only. Scoping:
/// <list type="bullet">
/// <item>Employees: Projects.ViewAllEmployeeTasks sees everyone; Projects.ViewEmployeeWorkReports sees the existing attendance data scope
/// (team / department / organization).</item>
/// <item>Projects: Projects.ViewReports (or being the project's manager) within the projects the caller can see.</item>
/// </list>
/// Hours shown are self-reported work updates and never attendance time.
/// </summary>
public sealed class ProjectMonitoringService(
    IApplicationDbContext db,
    IProjectAccessService access,
    IDataScopeService dataScope,
    TimeProvider clock) : IProjectMonitoringService
{
    private static readonly Error NoEmployeeAccess = Error.Forbidden("Monitoring.Forbidden", "You are not allowed to monitor employee work.");
    private static readonly Error NoReportAccess = Error.Forbidden("Monitoring.Forbidden", "You are not allowed to view project monitoring.");

    private sealed record TaskRow(int Id, int ProjectId, int ModuleId, ProjectTaskStatus Status, byte ProgressPercent, decimal? EstimatedHours, DateOnly? DueDate,
        DateTime? CompletedAtUtc)
    {
        public MonitoredTask Monitored => new(Status, ProgressPercent, EstimatedHours, DueDate);
    }

    private sealed record AssignmentRow(int TaskId, int EmployeeId);

    // ---------------------------------------------------------------- employees

    public async Task<Result<IReadOnlyList<EmployeeWorkRow>>> ListEmployeesAsync(string? search, CancellationToken cancellationToken = default)
    {
        if (await EmployeesInScopeAsync(cancellationToken) is not { } scope)
        {
            return NoEmployeeAccess;
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            scope = scope.Where(e => e.FirstName.Contains(s) || e.LastName.Contains(s) || e.EmployeeCode.Contains(s));
        }

        var employees = await scope.AsNoTracking()
            .Where(e => e.Status != EmploymentStatus.Exited || db.ProjectMembers.Any(m => m.EmployeeId == e.Id && m.ReleasedOn == null))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).Take(500)
            .Select(e => new { e.Id, e.EmployeeCode, e.FirstName, e.LastName, Department = e.Department!.Name, Designation = e.Designation!.Name, e.Status })
            .ToListAsync(cancellationToken);
        var ids = employees.Select(e => e.Id).ToList();
        var today = Today();

        var projects = await db.ProjectMembers.AsNoTracking().Where(m => ids.Contains(m.EmployeeId) && m.ReleasedOn == null && !m.Project!.IsArchived)
            .GroupBy(m => m.EmployeeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var modules = await db.ModuleMembers.AsNoTracking().Where(m => ids.Contains(m.EmployeeId) && m.ReleasedOn == null && !m.Module!.Project!.IsArchived)
            .GroupBy(m => m.EmployeeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var assigned = await (from a in db.TaskAssignments.AsNoTracking()
                              where ids.Contains(a.EmployeeId) && a.ReleasedOn == null && !a.Task!.Project!.IsArchived
                              select new { a.EmployeeId, Task = new MonitoredTask(a.Task!.Status, a.Task.ProgressPercent, a.Task.EstimatedHours, a.Task.DueDate) })
            .ToListAsync(cancellationToken);
        var weekAgo = today.AddDays(-6);
        var hours = await db.EmployeeWorkUpdates.AsNoTracking().Where(w => ids.Contains(w.EmployeeId) && w.WorkDate >= weekAgo && w.WorkDate <= today)
            .GroupBy(w => w.EmployeeId).Select(g => new { g.Key, Hours = g.Sum(w => w.HoursSpent) }).ToDictionaryAsync(x => x.Key, x => x.Hours, cancellationToken);

        return employees.Select(e =>
        {
            var mine = assigned.Where(a => a.EmployeeId == e.Id).Select(a => a.Task).ToList();
            var totals = WorkloadCalculator.Totals(mine, today);
            var load = WorkloadCalculator.Workload(mine);
            var active = projects.GetValueOrDefault(e.Id) + modules.GetValueOrDefault(e.Id) + load.OpenTasks;
            return new EmployeeWorkRow(e.Id, e.EmployeeCode, e.FirstName + " " + e.LastName, e.Department, e.Designation, e.Status,
                projects.GetValueOrDefault(e.Id), modules.GetValueOrDefault(e.Id), totals.Open, totals.Overdue, totals.Blocked, load.RemainingHours,
                hours.GetValueOrDefault(e.Id), NeedsReassignment(e.Status, active));
        }).ToList();
    }

    public async Task<Result<EmployeeMonitorDto>> GetEmployeeAsync(int employeeId, CancellationToken cancellationToken = default)
    {
        if (await EmployeesInScopeAsync(cancellationToken) is not { } scope)
        {
            return NoEmployeeAccess;
        }

        var e = await scope.AsNoTracking().Where(x => x.Id == employeeId)
            .Select(x => new EmployeeInfoDto(x.Id, x.EmployeeCode, x.FirstName + " " + x.LastName, x.Email, x.Department!.Name, x.Designation!.Name,
                x.Manager == null ? null : x.Manager.FirstName + " " + x.Manager.LastName, x.Status, x.DateOfJoining))
            .FirstOrDefaultAsync(cancellationToken);
        if (e is null)
        {
            return await db.Employees.AnyAsync(x => x.Id == employeeId, cancellationToken)
                ? CommonErrors.OutOfScope
                : CommonErrors.NotFound(nameof(Employee), employeeId);
        }

        var today = Today();
        var memberships = await db.ProjectMembers.AsNoTracking().Where(m => m.EmployeeId == employeeId)
            .Select(m => new { m.ProjectId, m.Project!.Code, m.Project.Name, m.Project.Status, m.Project.IsArchived, m.Role, m.Responsibility, m.AssignedOn, m.ReleasedOn, m.ReleaseReason })
            .ToListAsync(cancellationToken);
        var projectIds = memberships.Select(m => m.ProjectId).Distinct().ToList();
        var projectTasks = await TasksAsync(db.ProjectTasks.Where(t => projectIds.Contains(t.ProjectId)), cancellationToken);
        var moduleRows = await db.ModuleMembers.AsNoTracking().Where(mm => mm.EmployeeId == employeeId && mm.ReleasedOn == null && !mm.Module!.Project!.IsArchived)
            .Select(mm => new { mm.Module!.ProjectId, ProjectCode = mm.Module.Project!.Code, mm.ModuleId, mm.Module.Name, mm.Module.Status, mm.Responsibility,
                mm.IsModuleLead, mm.Module.IsCritical, mm.Module.DueDate })
            .ToListAsync(cancellationToken);
        var myTaskIds = await db.TaskAssignments.AsNoTracking().Where(a => a.EmployeeId == employeeId && a.ReleasedOn == null)
            .Select(a => a.TaskId).ToListAsync(cancellationToken);
        var myTasks = await TasksAsync(db.ProjectTasks.Where(t => myTaskIds.Contains(t.Id)), cancellationToken);

        var mineQuery = db.ProjectTasks.AsNoTracking().Where(t => myTaskIds.Contains(t.Id));
        var open = await TaskListProjector.ProjectAsync(db,
            mineQuery.Where(t => t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled)
                .OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.Id).Take(100), today, cancellationToken);
        var completed = await TaskListProjector.ProjectAsync(db,
            mineQuery.Where(t => t.Status == ProjectTaskStatus.Completed).OrderByDescending(t => t.CompletedAtUtc).Take(25), today, cancellationToken);
        var updates = await ProjectTaskService.LoadWorkUpdatesAsync(db, db.EmployeeWorkUpdates.Where(w => w.EmployeeId == employeeId)
            .OrderByDescending(w => w.WorkDate).ThenByDescending(w => w.Id).Take(30), cancellationToken);
        var hours = await db.EmployeeWorkUpdates.AsNoTracking().Where(w => w.EmployeeId == employeeId)
            .Select(w => new { w.WorkDate, w.HoursSpent }).ToListAsync(cancellationToken);

        int? ProjectProgress(int projectId) => WorkloadCalculator.Progress(projectTasks.Where(t => t.ProjectId == projectId).Select(t => t.Monitored));

        var current = memberships.Where(m => m.ReleasedOn is null && !m.IsArchived).OrderBy(m => m.Name)
            .Select(m => new EmployeeProjectDto(m.ProjectId, m.Code, m.Name, m.Status, m.Role, m.Responsibility, m.AssignedOn, null, null, ProjectProgress(m.ProjectId)))
            .ToList();
        var past = memberships.Where(m => m.ReleasedOn is not null || m.IsArchived).OrderByDescending(m => m.ReleasedOn ?? m.AssignedOn)
            .Select(m => new EmployeeProjectDto(m.ProjectId, m.Code, m.Name, m.Status, m.Role, m.Responsibility, m.AssignedOn, m.ReleasedOn, m.ReleaseReason,
                ProjectProgress(m.ProjectId)))
            .ToList();
        var modules = moduleRows.OrderBy(m => m.ProjectCode).ThenBy(m => m.Name)
            .Select(m => new EmployeeModuleDto(m.ProjectId, m.ProjectCode, m.ModuleId, m.Name, m.Status, m.Responsibility, m.IsModuleLead, m.IsCritical, m.DueDate,
                WorkloadCalculator.Progress(projectTasks.Where(t => t.ModuleId == m.ModuleId).Select(t => t.Monitored)),
                myTasks.Count(t => t.ModuleId == m.ModuleId && WorkloadCalculator.IsOpen(t.Status))))
            .ToList();
        var mine = myTasks.Select(t => t.Monitored).ToList();
        var load = WorkloadCalculator.Workload(mine);

        // Work of this employee that others wait for (Step 7 dependencies), per current project.
        var dependentWork = new List<EmployeeDependentWorkDto>();
        var criticality = 0;
        foreach (var p in current)
        {
            if (await ProjectGraphData.LoadAsync(db, p.ProjectId, today, includeProposed: false, cancellationToken) is not { } graph)
            {
                continue;
            }

            var edges = graph.ImpactEdges();
            criticality += DependencyAnalyzer.CriticalEmployees(graph).FirstOrDefault(c => c.EmployeeId == employeeId)?.Score ?? 0;
            foreach (var key in DependencyAnalyzer.OwnedOpenNodes(graph, employeeId).Distinct())
            {
                var waiting = DependencyGraph.Downstream(key, edges).Where(k => graph.Nodes[k].IsOpen).ToList();
                if (waiting.Count == 0)
                {
                    continue;
                }

                var node = graph.Nodes[key];
                dependentWork.Add(new EmployeeDependentWorkDto(p.ProjectId, p.Code, (node.Kind == DependencyKind.Module ? "Module " : string.Empty) + node.Label,
                    node.Status, node.IsBlocked, node.IsOverdue, waiting.Count,
                    [.. waiting.SelectMany(graph.AssigneesOf).Where(x => x != employeeId).Distinct()
                        .Select(x => graph.Employees.TryGetValue(x, out var n) ? n.Name : "#" + x).Order(StringComparer.Ordinal)]));
            }
        }

        return new EmployeeMonitorDto(
            e, NeedsReassignment(e.Status, current.Count + modules.Count + load.OpenTasks), current, past, modules,
            WorkloadCalculator.Totals(mine, today), load, WorkloadCalculator.Progress(mine), open, completed, updates,
            hours.Where(h => h.WorkDate >= today.AddDays(-6)).Sum(h => h.HoursSpent),
            hours.Where(h => h.WorkDate >= today.AddDays(-29)).Sum(h => h.HoursSpent),
            hours.Sum(h => h.HoursSpent),
            [.. dependentWork.OrderByDescending(d => d.WaitingItems)], criticality);
    }

    // ---------------------------------------------------------------- projects

    public async Task<Result<IReadOnlyList<ProjectMonitorRow>>> ListProjectsAsync(bool includeClosed, CancellationToken cancellationToken = default)
    {
        if (!await CanViewReportsAsync(cancellationToken))
        {
            return NoReportAccess;
        }

        var projects = await ReportableProjectsAsync(cancellationToken);
        if (!includeClosed)
        {
            projects = projects.Where(p => !p.IsArchived && p.Status != ProjectStatus.Completed && p.Status != ProjectStatus.Cancelled);
        }

        var rows = await projects.AsNoTracking().OrderBy(p => p.Name)
            .Select(p => new
            {
                p.Id, p.Code, p.Name, p.Status, p.ExpectedEndDate,
                Manager = p.ProjectManager == null ? null : p.ProjectManager.FirstName + " " + p.ProjectManager.LastName,
                Employees = db.ProjectMembers.Count(m => m.ProjectId == p.Id && m.ReleasedOn == null),
                Modules = db.ProjectModules.Count(m => m.ProjectId == p.Id),
            }).ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();
        var tasks = await TasksAsync(db.ProjectTasks.Where(t => ids.Contains(t.ProjectId)), cancellationToken);
        var today = Today();

        return rows.Select(r =>
        {
            var mine = tasks.Where(t => t.ProjectId == r.Id).Select(t => t.Monitored).ToList();
            return new ProjectMonitorRow(r.Id, r.Code, r.Name, r.Status, r.Manager, r.Employees, r.Modules, WorkloadCalculator.Totals(mine, today),
                WorkloadCalculator.Progress(mine), r.ExpectedEndDate,
                r.ExpectedEndDate < today && r.Status is not (ProjectStatus.Completed or ProjectStatus.Cancelled));
        }).ToList();
    }

    public async Task<Result<ProjectMonitorDto>> GetProjectAsync(int projectId, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists)
        {
            return CommonErrors.NotFound(nameof(Project), projectId);
        }

        if (!rights.CanView || !(rights.IsProjectManager || (await access.GetPermissionsAsync(cancellationToken)).Contains(P.ViewReports)))
        {
            return NoReportAccess;
        }

        var today = Today();
        var p = await db.Projects.AsNoTracking().Where(x => x.Id == projectId)
            .Select(x => new
            {
                x.Code, x.Name, x.Status, x.Priority, x.StartDate, x.ExpectedEndDate,
                Manager = x.ProjectManager == null ? null : x.ProjectManager.FirstName + " " + x.ProjectManager.LastName,
                Department = x.Department == null ? null : x.Department.Name,
            }).FirstAsync(cancellationToken);
        var tasks = await TasksAsync(db.ProjectTasks.Where(t => t.ProjectId == projectId), cancellationToken);
        var taskIds = tasks.Select(t => t.Id).ToList();
        var assignments = await db.TaskAssignments.AsNoTracking().Where(a => taskIds.Contains(a.TaskId) && a.ReleasedOn == null)
            .Select(a => new AssignmentRow(a.TaskId, a.EmployeeId)).ToListAsync(cancellationToken);
        var members = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId && m.ReleasedOn == null)
            .Select(m => new { m.EmployeeId, m.Employee!.EmployeeCode, Name = m.Employee.FirstName + " " + m.Employee.LastName, m.Role, m.Responsibility, m.Employee.Status })
            .ToListAsync(cancellationToken);
        var modules = await db.ProjectModules.AsNoTracking().Where(m => m.ProjectId == projectId).OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .Select(m => new { m.Id, m.Name, m.Status, m.IsCritical, m.DueDate }).ToListAsync(cancellationToken);
        var moduleMembers = await db.ModuleMembers.AsNoTracking().Where(mm => mm.Module!.ProjectId == projectId && mm.ReleasedOn == null)
            .Select(mm => new ModuleAssignmentDto(mm.EmployeeId, mm.Employee!.FirstName + " " + mm.Employee.LastName, mm.ModuleId, mm.Module!.Name,
                mm.Responsibility, mm.IsModuleLead, mm.Module.Status))
            .ToListAsync(cancellationToken);
        var hours = await db.EmployeeWorkUpdates.AsNoTracking().Where(w => w.ProjectId == projectId)
            .GroupBy(w => w.EmployeeId).Select(g => new { g.Key, Hours = g.Sum(w => w.HoursSpent) }).ToDictionaryAsync(x => x.Key, x => x.Hours, cancellationToken);

        var all = tasks.Select(t => t.Monitored).ToList();
        var employees = members.OrderBy(m => m.Role).ThenBy(m => m.Name, StringComparer.Ordinal).Select(m =>
        {
            var mine = tasks.Where(t => assignments.Any(a => a.TaskId == t.Id && a.EmployeeId == m.EmployeeId)).Select(t => t.Monitored).ToList();
            return new ProjectEmployeeProgressDto(m.EmployeeId, m.EmployeeCode, m.Name, m.Role, m.Responsibility,
                [.. moduleMembers.Where(x => x.EmployeeId == m.EmployeeId).Select(x => x.ModuleName).Order(StringComparer.Ordinal)],
                WorkloadCalculator.Totals(mine, today), WorkloadCalculator.Progress(mine), WorkloadCalculator.Workload(mine).RemainingHours,
                hours.GetValueOrDefault(m.EmployeeId), m.Status);
        }).ToList();
        var moduleProgress = modules.Select(m =>
        {
            var mine = tasks.Where(t => t.ModuleId == m.Id).Select(t => t.Monitored).ToList();
            return new ModuleProgressDto(m.Id, m.Name, m.Status, m.IsCritical, m.DueDate,
                m.DueDate < today && m.Status is not (ModuleStatus.Completed or ModuleStatus.Cancelled),
                moduleMembers.Count(x => x.ModuleId == m.Id), WorkloadCalculator.Totals(mine, today), WorkloadCalculator.Progress(mine));
        }).ToList();

        var open = db.ProjectTasks.AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled);
        var graph = (await ProjectGraphData.LoadAsync(db, projectId, today, includeProposed: false, cancellationToken))!;
        var overdue = await TaskListProjector.ProjectAsync(db, open.Where(t => t.DueDate < today).OrderBy(t => t.DueDate).Take(50), today, cancellationToken);
        var upcoming = await TaskListProjector.ProjectAsync(db,
            open.Where(t => t.DueDate >= today && t.DueDate <= today.AddDays(14)).OrderBy(t => t.DueDate).Take(50), today, cancellationToken);
        var blocked = await TaskListProjector.ProjectAsync(db,
            open.Where(t => t.Status == ProjectTaskStatus.Blocked).OrderBy(t => t.DueDate).Take(50), today, cancellationToken);

        return new ProjectMonitorDto(
            projectId, p.Code, p.Name, p.Status, p.Priority, p.Manager, p.Department, p.StartDate, p.ExpectedEndDate,
            p.ExpectedEndDate < today && p.Status is not (ProjectStatus.Completed or ProjectStatus.Cancelled),
            WorkloadCalculator.Progress(all), WorkloadCalculator.Totals(all, today), WorkloadCalculator.Workload(all), hours.Values.Sum(),
            employees, [.. moduleMembers.OrderBy(x => x.ModuleName, StringComparer.Ordinal).ThenBy(x => x.EmployeeName, StringComparer.Ordinal)],
            moduleProgress, overdue, upcoming, blocked,
            graph.ModuleEdges.Count + graph.TaskEdges.Count, DependencyAnalyzer.Bottlenecks(graph), DependencyAnalyzer.CriticalEmployees(graph),
            DependencyAnalyzer.SingleOwnerModules(graph));
    }

    // ---------------------------------------------------------------- dashboard

    public async Task<Result<ProjectDashboardSummary>> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanViewReportsAsync(cancellationToken))
        {
            return NoReportAccess;
        }

        var today = Today();
        var visible = await ReportableProjectsAsync(cancellationToken);
        var projects = await visible.AsNoTracking().Where(p => !p.IsArchived).Select(p => new { p.Id, p.Status, p.IsActive }).ToListAsync(cancellationToken);
        var ids = projects.Select(p => p.Id).ToList();
        var tasks = await TasksAsync(db.ProjectTasks.Where(t => ids.Contains(t.ProjectId)), cancellationToken);
        var modules = await db.ProjectModules.AsNoTracking().Where(m => ids.Contains(m.ProjectId)).Select(m => m.Status).ToListAsync(cancellationToken);

        var inScope = await EmployeesInScopeAsync(cancellationToken) ?? db.Employees.Where(_ => false);
        var scopeIds = await inScope.AsNoTracking()
            .Where(e => e.Status == EmploymentStatus.Active || e.Status == EmploymentStatus.Probation || e.Status == EmploymentStatus.Notice)
            .Select(e => e.Id).ToListAsync(cancellationToken);
        var memberships = await db.ProjectMembers.AsNoTracking().Where(m => ids.Contains(m.ProjectId) && m.ReleasedOn == null && scopeIds.Contains(m.EmployeeId))
            .Select(m => m.EmployeeId).ToListAsync(cancellationToken);
        var moduleMemberships = await db.ModuleMembers.AsNoTracking()
            .Where(m => ids.Contains(m.Module!.ProjectId) && m.ReleasedOn == null && scopeIds.Contains(m.EmployeeId))
            .Select(m => m.EmployeeId).ToListAsync(cancellationToken);
        var overdueTaskIds = tasks.Where(t => WorkloadCalculator.IsOpen(t.Status) && t.DueDate < today).Select(t => t.Id).ToList();
        var withOverdue = await db.TaskAssignments.AsNoTracking()
            .Where(a => overdueTaskIds.Contains(a.TaskId) && a.ReleasedOn == null && scopeIds.Contains(a.EmployeeId))
            .Select(a => a.EmployeeId).Distinct().CountAsync(cancellationToken);

        var assigned = memberships.Distinct().Count();
        var counted = modules.Count(s => s != ModuleStatus.Cancelled);
        var modulesCompleted = modules.Count(s => s == ModuleStatus.Completed);
        var countedProjects = projects.Count(p => p.Status != ProjectStatus.Cancelled);

        return new ProjectDashboardSummary(
            new ProjectCounts(projects.Count, projects.Count(p => p.IsActive && p.Status is not (ProjectStatus.Completed or ProjectStatus.Cancelled)),
                projects.Count(p => p.Status is ProjectStatus.Planning or ProjectStatus.NotStarted), projects.Count(p => p.Status == ProjectStatus.InProgress),
                projects.Count(p => p.Status == ProjectStatus.OnHold), projects.Count(p => p.Status == ProjectStatus.Blocked),
                projects.Count(p => p.Status == ProjectStatus.Completed), projects.Count(p => p.Status == ProjectStatus.Cancelled)),
            new EmployeeCounts(scopeIds.Count, assigned, scopeIds.Count - assigned, memberships.GroupBy(x => x).Count(g => g.Count() > 1),
                moduleMemberships.GroupBy(x => x).Count(g => g.Count() > 1), withOverdue),
            WorkloadCalculator.Totals(tasks.Select(t => t.Monitored), today),
            WorkloadCalculator.Progress(tasks.Select(t => t.Monitored)),
            countedProjects == 0 ? null : (int)Math.Round(100m * projects.Count(p => p.Status == ProjectStatus.Completed) / countedProjects, MidpointRounding.AwayFromZero),
            counted == 0 ? null : (int)Math.Round(100m * modulesCompleted / counted, MidpointRounding.AwayFromZero),
            modules.Count, modulesCompleted, today);
    }

    public async Task<Result<IReadOnlyList<ProjectProgressPoint>>> GetProjectProgressAsync(CancellationToken cancellationToken = default)
    {
        var rows = await ListProjectsAsync(includeClosed: false, cancellationToken);
        return rows.IsFailure
            ? rows.Error
            : rows.Value.Select(r => new ProjectProgressPoint(r.ProjectId, r.Code, r.Name, r.Status, r.Progress, r.Tasks.Open, r.Tasks.Overdue)).ToList();
    }

    public async Task<Result<IReadOnlyList<EmployeeLoadPoint>>> GetEmployeeLoadAsync(int take, CancellationToken cancellationToken = default)
    {
        if (!await CanViewReportsAsync(cancellationToken))
        {
            return NoReportAccess;
        }

        var today = Today();
        var since = today.AddDays(-29);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddDays(-30);
        var visible = (await ReportableProjectsAsync(cancellationToken)).Where(p => !p.IsArchived).Select(p => p.Id);
        var inScope = (await EmployeesInScopeAsync(cancellationToken) ?? db.Employees.Where(_ => false)).Select(e => e.Id);

        var assigned = await db.TaskAssignments.AsNoTracking()
            .Where(a => a.ReleasedOn == null && visible.Contains(a.Task!.ProjectId) && inScope.Contains(a.EmployeeId))
            .Select(a => new { a.EmployeeId, a.Task!.ProjectId, a.Task.Status, a.Task.ProgressPercent, a.Task.EstimatedHours, a.Task.DueDate, a.Task.CompletedAtUtc })
            .ToListAsync(cancellationToken);
        var hours = await db.EmployeeWorkUpdates.AsNoTracking()
            .Where(w => w.WorkDate >= since && visible.Contains(w.ProjectId) && inScope.Contains(w.EmployeeId))
            .GroupBy(w => w.EmployeeId).Select(g => new { g.Key, Hours = g.Sum(w => w.HoursSpent) }).ToDictionaryAsync(x => x.Key, x => x.Hours, cancellationToken);
        var projectsPer = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ReleasedOn == null && visible.Contains(m.ProjectId) && inScope.Contains(m.EmployeeId))
            .GroupBy(m => m.EmployeeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var people = assigned.Select(a => a.EmployeeId).Concat(hours.Keys).Concat(projectsPer.Keys).Distinct().ToList();
        var names = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id))
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName }).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        return people.Select(id =>
        {
            var mine = assigned.Where(a => a.EmployeeId == id).ToList();
            var monitored = mine.Select(a => new MonitoredTask(a.Status, a.ProgressPercent, a.EstimatedHours, a.DueDate)).ToList();
            var totals = WorkloadCalculator.Totals(monitored, today);
            return new EmployeeLoadPoint(id, names.GetValueOrDefault(id, "#" + id), projectsPer.GetValueOrDefault(id), totals.Open, totals.Overdue,
                WorkloadCalculator.Workload(monitored).RemainingHours,
                mine.Count(a => a.Status == ProjectTaskStatus.Completed && a.CompletedAtUtc >= sinceUtc), hours.GetValueOrDefault(id));
        })
        .OrderByDescending(x => x.RemainingHours).ThenByDescending(x => x.OpenTasks).ThenBy(x => x.Name, StringComparer.Ordinal)
        .Take(Math.Clamp(take, 1, 100)).ToList();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Employees the caller may monitor, or null when the caller has no employee-monitoring permission.</summary>
    private async Task<IQueryable<Employee>?> EmployeesInScopeAsync(CancellationToken cancellationToken)
    {
        var perms = await access.GetPermissionsAsync(cancellationToken);
        if (perms.Contains(P.ViewAllEmployeeTasks))
        {
            return db.Employees;
        }

        if (!perms.Contains(P.ViewEmployeeWorkReports))
        {
            return null;
        }

        var scope = await dataScope.GetAttendanceScopeAsync(cancellationToken);
        return scope.Level == DataScopeLevel.None ? null : dataScope.Apply(db.Employees, scope);
    }

    private async Task<bool> CanViewReportsAsync(CancellationToken cancellationToken) =>
        (await access.GetPermissionsAsync(cancellationToken)).Contains(P.ViewReports);

    private Task<IQueryable<Project>> ReportableProjectsAsync(CancellationToken cancellationToken) => access.VisibleProjectsAsync(cancellationToken);

    private static async Task<List<TaskRow>> TasksAsync(IQueryable<ProjectTask> query, CancellationToken cancellationToken) =>
        await query.AsNoTracking()
            .Select(t => new TaskRow(t.Id, t.ProjectId, t.ModuleId, t.Status, t.ProgressPercent, t.EstimatedHours, t.DueDate, t.CompletedAtUtc))
            .ToListAsync(cancellationToken);

    /// <summary>An exited or suspended employee who still holds project, module or task assignments.</summary>
    internal static bool NeedsReassignment(EmploymentStatus status, int activeAssignments) =>
        activeAssignments > 0 && status is EmploymentStatus.Exited or EmploymentStatus.Suspended;

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
}
