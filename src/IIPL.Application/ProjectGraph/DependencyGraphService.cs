using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Dependencies;
using IIPL.Application.Organization;
using IIPL.Application.Projects;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.ProjectGraph;

public sealed record GraphModuleOption(int Id, int ProjectId, string Name);

/// <summary>The dependency graph in the shape agreed in the Step 2 design (section F), plus filter options.</summary>
public sealed record DependencyGraphDto(
    DateTime GeneratedAtUtc, GraphFilter Filters, IReadOnlyList<GraphNodeDto> Nodes, IReadOnlyList<GraphEdgeDto> Edges, GraphInsightsDto Insights,
    int TotalNodes, bool Truncated, string? Message, IReadOnlyList<LookupItem> ProjectOptions, IReadOnlyList<GraphModuleOption> ModuleOptions,
    IReadOnlyList<LookupItem> EmployeeOptions);

public interface IDependencyGraphService
{
    Task<Result<DependencyGraphDto>> GetAsync(GraphFilter filter, CancellationToken cancellationToken = default);
}

/// <summary>
/// Interactive dependency graph data (Phase 2, Step 8). Projects come from <see cref="IProjectAccessService"/>: with
/// Projects.ViewDependencies (or ManageDependencies) every visible project, otherwise only projects the caller manages. Archived projects
/// appear only when selected explicitly. Approved dependencies only.
/// </summary>
public sealed class DependencyGraphService(IApplicationDbContext db, IProjectAccessService access, ICurrentUser currentUser, TimeProvider clock)
    : IDependencyGraphService
{
    public async Task<Result<DependencyGraphDto>> GetAsync(GraphFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var perms = await access.GetPermissionsAsync(cancellationToken);
        var projects = await access.VisibleProjectsAsync(cancellationToken);
        if (!perms.Contains(P.ViewDependencies) && !perms.Contains(P.ManageDependencies))
        {
            var me = currentUser.EmployeeId ?? -1;
            projects = projects.Where(p => p.ProjectManagerEmployeeId == me);
        }

        var options = await projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name)
            .Select(p => new LookupItem(p.Id, p.Code + " · " + p.Name)).ToListAsync(cancellationToken);
        List<int> ids;
        if (filter.ProjectId is { } projectId)
        {
            var rights = await access.GetAccessAsync(projectId, cancellationToken);
            if (!rights.Exists)
            {
                return CommonErrors.NotFound(nameof(Project), projectId);
            }

            if (!rights.CanViewDependencies)
            {
                return Error.Forbidden("Dependency.Forbidden", "You are not allowed to view the dependencies of this project.");
            }

            ids = [projectId];
        }
        else
        {
            ids = [.. options.Select(o => o.Id)];
        }

        if (filter.ModuleId is { } moduleId)
        {
            var moduleProject = await db.ProjectModules.Where(m => m.Id == moduleId).Select(m => (int?)m.ProjectId).FirstOrDefaultAsync(cancellationToken);
            ids = moduleProject is { } mp && ids.Contains(mp) ? [mp] : [];
        }

        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var graphs = new List<ProjectGraphData>();
        foreach (var id in ids)
        {
            if (await ProjectGraphData.LoadAsync(db, id, today, includeProposed: false, cancellationToken) is { } g)
            {
                graphs.Add(g);
            }
        }

        var built = DependencyGraphBuilder.Build(graphs, filter);
        return new DependencyGraphDto(clock.GetUtcNow().UtcDateTime, filter, built.Nodes, built.Edges, built.Insights, built.TotalNodes, built.Truncated,
            built.Message, options,
            [.. graphs.SelectMany(g => g.Modules.Select(m => new GraphModuleOption(m.EntityId, g.ProjectId, g.ProjectCode + " · " + m.Label)))
                .OrderBy(m => m.Name, StringComparer.Ordinal)],
            [.. graphs.SelectMany(g => g.Employees).GroupBy(e => e.Key).Select(e => new LookupItem(e.Key, e.First().Value.Name))
                .OrderBy(e => e.Name, StringComparer.Ordinal)]);
    }
}
