using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Organization;
using IIPL.Application.Projects;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.Dependencies;

public sealed record DependencyAnalysisDto(
    int ProjectId, string Code, string Name, int ApprovedDependencies, int ProposedDependencies,
    IReadOnlyList<CriticalEmployeeDto> CriticalEmployees, IReadOnlyList<EmployeeModuleLink> CriticalModuleMembers,
    IReadOnlyList<RequiredByOthersDto> RequiredByOthers, IReadOnlyList<SharedEmployeeDto> SharedEmployees,
    IReadOnlyList<MultipleDependentTasksDto> MultipleDependentTasks, IReadOnlyList<SingleOwnerModuleDto> SingleOwnerModules,
    IReadOnlyList<BottleneckDto> Bottlenecks, IReadOnlyList<LookupItem> Employees);

public sealed record DashboardBottleneckDto(int ProjectId, string ProjectCode, BottleneckDto Bottleneck);

public sealed record DashboardCriticalEmployeeDto(int EmployeeId, string Name, int Score, IReadOnlyList<string> Projects, IReadOnlyList<string> Reasons);

public sealed record DependencyDashboardDto(
    int ApprovedDependencies, int ProposedDependencies, int BlockingDependencies, IReadOnlyList<DashboardBottleneckDto> Bottlenecks,
    IReadOnlyList<DashboardCriticalEmployeeDto> CriticalEmployees);

public interface IDependencyAnalysisService
{
    Task<Result<DependencyAnalysisDto>> AnalyzeAsync(int projectId, CancellationToken cancellationToken = default);

    Task<Result<DelayImpactDto>> DelayImpactAsync(int projectId, int employeeId, int delayDays, CancellationToken cancellationToken = default);

    /// <summary>Critical dependencies and bottlenecks across the projects the caller can report on (management dashboard).</summary>
    Task<Result<DependencyDashboardDto>> DashboardAsync(int take, CancellationToken cancellationToken = default);
}

/// <summary>Dependency analysis (Phase 2, Step 7): critical employees, single-owner modules, bottlenecks and delay impact.</summary>
public sealed class DependencyAnalysisService(IApplicationDbContext db, IProjectAccessService access, TimeProvider clock) : IDependencyAnalysisService
{
    private static readonly Error NoView = Error.Forbidden("Dependency.Forbidden", "You are not allowed to view the dependencies of this project.");

    public async Task<Result<DependencyAnalysisDto>> AnalyzeAsync(int projectId, CancellationToken cancellationToken = default)
    {
        if (await LoadAsync(projectId, cancellationToken) is not { } loaded)
        {
            return CommonErrors.NotFound(nameof(Project), projectId);
        }

        if (loaded.Error is not null)
        {
            return loaded.Error;
        }

        var g = loaded.Graph!;
        var proposed = await db.ModuleDependencies.CountAsync(d => d.ProjectId == projectId && d.Status == DependencyStatus.Proposed, cancellationToken)
            + await db.TaskDependencies.CountAsync(d => d.ProjectId == projectId && d.Status == DependencyStatus.Proposed, cancellationToken);

        return new DependencyAnalysisDto(projectId, g.ProjectCode, g.ProjectName, g.ModuleEdges.Count + g.TaskEdges.Count, proposed,
            DependencyAnalyzer.CriticalEmployees(g), DependencyAnalyzer.CriticalModuleMembers(g), DependencyAnalyzer.RequiredByOthers(g),
            DependencyAnalyzer.SharedEmployees(g), DependencyAnalyzer.MultipleDependentTasks(g), DependencyAnalyzer.SingleOwnerModules(g),
            DependencyAnalyzer.Bottlenecks(g),
            [.. g.Employees.Where(e => g.TaskAssignees.Any(a => a.EmployeeId == e.Key)).OrderBy(e => e.Value.Name, StringComparer.Ordinal)
                .Select(e => new LookupItem(e.Key, e.Value.Name))]);
    }

    public async Task<Result<DelayImpactDto>> DelayImpactAsync(int projectId, int employeeId, int delayDays, CancellationToken cancellationToken = default)
    {
        if (await LoadAsync(projectId, cancellationToken) is not { } loaded)
        {
            return CommonErrors.NotFound(nameof(Project), projectId);
        }

        if (loaded.Error is not null)
        {
            return loaded.Error;
        }

        if (!loaded.Graph!.Employees.ContainsKey(employeeId))
        {
            return Error.Validation("Dependency.Employee", "The employee has no assignments in this project.");
        }

        return DependencyAnalyzer.DelayImpact(loaded.Graph, employeeId, delayDays, Today());
    }

    public async Task<Result<DependencyDashboardDto>> DashboardAsync(int take, CancellationToken cancellationToken = default)
    {
        var perms = await access.GetPermissionsAsync(cancellationToken);
        if (!perms.Contains(P.ViewReports))
        {
            return Error.Forbidden("Monitoring.Forbidden", "You are not allowed to view project monitoring.");
        }

        var ids = await (await access.VisibleProjectsAsync(cancellationToken))
            .Where(p => !p.IsArchived && p.Status != ProjectStatus.Completed && p.Status != ProjectStatus.Cancelled)
            .Select(p => p.Id).ToListAsync(cancellationToken);
        var today = Today();
        var bottlenecks = new List<DashboardBottleneckDto>();
        var critical = new List<(int ProjectId, string Code, CriticalEmployeeDto Employee)>();
        int approved = 0, blocking = 0;
        foreach (var id in ids)
        {
            var g = (await ProjectGraphData.LoadAsync(db, id, today, includeProposed: false, cancellationToken))!;
            approved += g.ModuleEdges.Count + g.TaskEdges.Count;
            blocking += g.ModuleEdges.Count(e => g.Nodes[ProjectGraphData.ModuleKey(e.Prerequisite)].IsOpen && g.Nodes[ProjectGraphData.ModuleKey(e.Dependent)].IsOpen)
                + g.TaskEdges.Count(e => g.Nodes[ProjectGraphData.TaskKey(e.Prerequisite)].IsOpen && g.Nodes[ProjectGraphData.TaskKey(e.Dependent)].IsOpen);
            bottlenecks.AddRange(DependencyAnalyzer.Bottlenecks(g).Select(b => new DashboardBottleneckDto(id, g.ProjectCode, b)));
            critical.AddRange(DependencyAnalyzer.CriticalEmployees(g).Select(c => (id, g.ProjectCode, c)));
        }

        var proposed = await db.ModuleDependencies.CountAsync(d => ids.Contains(d.ProjectId) && d.Status == DependencyStatus.Proposed, cancellationToken)
            + await db.TaskDependencies.CountAsync(d => ids.Contains(d.ProjectId) && d.Status == DependencyStatus.Proposed, cancellationToken);
        take = Math.Clamp(take, 1, 50);
        return new DependencyDashboardDto(approved, proposed, blocking,
            [.. bottlenecks.OrderByDescending(b => b.Bottleneck.DownstreamCount).ThenBy(b => b.ProjectCode, StringComparer.Ordinal).Take(take)],
            [.. critical.GroupBy(c => c.Employee.EmployeeId)
                .Select(g => new DashboardCriticalEmployeeDto(g.Key, g.First().Employee.Name, g.Sum(x => x.Employee.Score),
                    [.. g.Select(x => x.Code).Distinct().Order(StringComparer.Ordinal)],
                    [.. g.SelectMany(x => x.Employee.Reasons.Select(r => x.Code + ": " + r)).Take(4)]))
                .OrderByDescending(c => c.Score).ThenBy(c => c.Name, StringComparer.Ordinal).Take(take)]);
    }

    private sealed record Loaded(ProjectGraphData? Graph, Error? Error);

    private async Task<Loaded?> LoadAsync(int projectId, CancellationToken cancellationToken)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists)
        {
            return null;
        }

        return rights.CanViewDependencies
            ? new Loaded(await ProjectGraphData.LoadAsync(db, projectId, Today(), includeProposed: false, cancellationToken), null)
            : new Loaded(null, rights.CanView ? NoView : CommonErrors.OutOfScope);
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
}
