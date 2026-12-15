using IIPL.Application.Abstractions;
using IIPL.Application.Projects;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Dependencies;

/// <summary>Module or task node of one project's dependency graph. Keys are "m:{id}" and "t:{id}".</summary>
public sealed record GraphNode(
    string Key, DependencyKind Kind, int EntityId, int ModuleId, string Label, string Status, bool IsOpen, bool IsBlocked, bool IsOverdue,
    bool IsCritical, DateOnly? DueDate, int ProgressPercent, decimal? EstimatedHours = null);

/// <summary>
/// Everything one project's dependency analysis needs, loaded with a handful of queries (Phase 2, Step 7).
/// Combined edges (dependent ← prerequisite):
/// <list type="bullet">
/// <item>task dependency: t:D ← t:P;</item>
/// <item>module dependency B ← A: m:B ← m:A, and every task of B ← m:A (B's tasks cannot start before A is completed);</item>
/// <item>module completion: m:M ← each task of M (a module completes only when its tasks do).</item>
/// </list>
/// The combined form also catches cross-level deadlocks (a task of A waiting for a task of B while module A waits for module B).
/// </summary>
public sealed class ProjectGraphData
{
    public required int ProjectId { get; init; }
    public required string ProjectCode { get; init; }
    public required string ProjectName { get; init; }
    public required bool ProjectIsArchived { get; init; }
    public ProjectStatus ProjectStatus { get; init; }
    public required IReadOnlyDictionary<string, GraphNode> Nodes { get; init; }
    public required IReadOnlyList<DependencyEdge<int>> ModuleEdges { get; init; }
    public required IReadOnlyList<DependencyEdge<int>> TaskEdges { get; init; }
    public required IReadOnlyList<(int ModuleId, int EmployeeId, bool IsLead)> ModuleMembers { get; init; }
    public required IReadOnlyList<(int TaskId, int EmployeeId)> TaskAssignees { get; init; }
    public required IReadOnlyDictionary<int, (string Name, string Code, EmploymentStatus Status)> Employees { get; init; }

    public static string ModuleKey(int id) => "m:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string TaskKey(int id) => "t:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public IEnumerable<GraphNode> Tasks => Nodes.Values.Where(n => n.Kind == DependencyKind.Task);

    public IEnumerable<GraphNode> Modules => Nodes.Values.Where(n => n.Kind == DependencyKind.Module);

    /// <summary>Combined module + task edges (see class remarks), optionally including an extra edge being tested.</summary>
    public List<DependencyEdge<string>> CombinedEdges()
    {
        var edges = new List<DependencyEdge<string>>();
        edges.AddRange(TaskEdges.Select(e => new DependencyEdge<string>(TaskKey(e.Dependent), TaskKey(e.Prerequisite))));
        var tasksByModule = Tasks.ToLookup(t => t.ModuleId);
        foreach (var e in ModuleEdges)
        {
            edges.Add(new DependencyEdge<string>(ModuleKey(e.Dependent), ModuleKey(e.Prerequisite)));
            edges.AddRange(tasksByModule[e.Dependent].Select(t => new DependencyEdge<string>(t.Key, ModuleKey(e.Prerequisite))));
        }

        edges.AddRange(Tasks.Select(t => new DependencyEdge<string>(ModuleKey(t.ModuleId), t.Key)));
        return edges;
    }

    /// <summary>
    /// Edges used for impact analysis: like <see cref="CombinedEdges"/>, but a task reaches its own module only when that module gates
    /// other modules, so a task without real dependents has no downstream impact.
    /// </summary>
    public List<DependencyEdge<string>> ImpactEdges()
    {
        var gating = ModuleEdges.Select(e => e.Prerequisite).ToHashSet();
        return [.. CombinedEdges().Where(e => !(e.Dependent.StartsWith("m:", StringComparison.Ordinal) && e.Prerequisite.StartsWith("t:", StringComparison.Ordinal))
            || gating.Contains(Nodes[e.Dependent].EntityId))];
    }

    public IEnumerable<int> AssigneesOf(string key) => Nodes.TryGetValue(key, out var n)
        ? n.Kind == DependencyKind.Task
            ? TaskAssignees.Where(a => a.TaskId == n.EntityId).Select(a => a.EmployeeId)
            : ModuleMembers.Where(m => m.ModuleId == n.EntityId).Select(m => m.EmployeeId)
        : [];

    internal static async Task<ProjectGraphData?> LoadAsync(IApplicationDbContext db, int projectId, DateOnly today, bool includeProposed,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId)
            .Select(p => new { p.Code, p.Name, p.IsArchived, p.Status }).FirstOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return null;
        }

        var modules = await db.ProjectModules.AsNoTracking().Where(m => m.ProjectId == projectId)
            .Select(m => new { m.Id, m.Name, m.Status, m.IsCritical, m.DueDate }).ToListAsync(cancellationToken);
        var tasks = await db.ProjectTasks.AsNoTracking().Where(t => t.ProjectId == projectId)
            .Select(t => new { t.Id, t.ModuleId, t.TaskNumber, t.Title, t.Status, t.DueDate, t.ProgressPercent, t.EstimatedHours }).ToListAsync(cancellationToken);
        var moduleEdges = await db.ModuleDependencies.AsNoTracking()
            .Where(d => d.ProjectId == projectId && (d.Status == DependencyStatus.Approved || (includeProposed && d.Status == DependencyStatus.Proposed)))
            .Select(d => new DependencyEdge<int>(d.ModuleId, d.DependsOnModuleId)).ToListAsync(cancellationToken);
        var taskEdges = await db.TaskDependencies.AsNoTracking()
            .Where(d => d.ProjectId == projectId && (d.Status == DependencyStatus.Approved || (includeProposed && d.Status == DependencyStatus.Proposed)))
            .Select(d => new DependencyEdge<int>(d.TaskId, d.DependsOnTaskId)).ToListAsync(cancellationToken);
        var members = await db.ModuleMembers.AsNoTracking().Where(mm => mm.Module!.ProjectId == projectId && mm.ReleasedOn == null)
            .Select(mm => new { mm.ModuleId, mm.EmployeeId, mm.IsModuleLead }).ToListAsync(cancellationToken);
        var taskIds = tasks.Select(t => t.Id).ToList();
        var assignees = await db.TaskAssignments.AsNoTracking().Where(a => taskIds.Contains(a.TaskId) && a.ReleasedOn == null)
            .Select(a => new { a.TaskId, a.EmployeeId }).ToListAsync(cancellationToken);
        var people = members.Select(m => m.EmployeeId).Concat(assignees.Select(a => a.EmployeeId)).Distinct().ToList();
        var employees = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id))
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName, e.EmployeeCode, e.Status })
            .ToDictionaryAsync(e => e.Id, e => (e.Name, e.EmployeeCode, e.Status), cancellationToken);

        var nodes = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
        foreach (var m in modules)
        {
            var open = m.Status is not (ModuleStatus.Completed or ModuleStatus.Cancelled);
            var progress = ProgressCalculator.Weighted(tasks.Where(t => t.ModuleId == m.Id)
                .Select(t => new TaskProgressInput(t.Status, t.ProgressPercent, t.EstimatedHours))) ?? (m.Status == ModuleStatus.Completed ? 100 : 0);
            nodes[ModuleKey(m.Id)] = new GraphNode(ModuleKey(m.Id), DependencyKind.Module, m.Id, m.Id, m.Name, ProjectLabels.Of(m.Status), open,
                m.Status == ModuleStatus.Blocked, open && m.DueDate < today, m.IsCritical, m.DueDate, progress);
        }

        var critical = modules.Where(m => m.IsCritical).Select(m => m.Id).ToHashSet();
        foreach (var t in tasks)
        {
            var open = t.Status is not (ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled);
            nodes[TaskKey(t.Id)] = new GraphNode(TaskKey(t.Id), DependencyKind.Task, t.Id, t.ModuleId,
                ProjectTaskService.TaskKey(project.Code, t.TaskNumber) + " " + t.Title, ProjectLabels.Of(t.Status), open,
                t.Status == ProjectTaskStatus.Blocked, open && t.DueDate < today, critical.Contains(t.ModuleId), t.DueDate, t.ProgressPercent, t.EstimatedHours);
        }

        return new ProjectGraphData
        {
            ProjectId = projectId,
            ProjectCode = project.Code,
            ProjectName = project.Name,
            ProjectIsArchived = project.IsArchived,
            ProjectStatus = project.Status,
            Nodes = nodes,
            ModuleEdges = moduleEdges,
            TaskEdges = taskEdges,
            ModuleMembers = [.. members.Select(m => (m.ModuleId, m.EmployeeId, m.IsModuleLead))],
            TaskAssignees = [.. assignees.Select(a => (a.TaskId, a.EmployeeId))],
            Employees = employees,
        };
    }
}
