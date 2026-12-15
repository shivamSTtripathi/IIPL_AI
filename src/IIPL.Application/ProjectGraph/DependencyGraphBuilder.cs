using IIPL.Application.Dependencies;
using IIPL.Application.Projects;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;

namespace IIPL.Application.ProjectGraph;

/// <summary>Server-side filters of the dependency graph. Status: open, blocked, overdue, completed or critical.</summary>
public sealed record GraphFilter(int? ProjectId = null, int? EmployeeId = null, int? ModuleId = null, string? Status = null);

/// <summary>
/// A graph node. Ids: "p:{id}" project, "m:{id}" module, "t:{id}" task, "e:{id}" employee. <see cref="Layer"/> is the hierarchy column
/// (longest path over contains and dependency edges, left to right); employees get the layer of the leftmost item they work on.
/// </summary>
public sealed record GraphNodeDto(
    string Id, string Kind, int EntityId, int? ProjectId, int? ModuleId, string Label, string? Status, int? Progress, bool IsCritical,
    bool IsBlocked, bool IsOverdue, int Layer, DateOnly? DueDate = null, string? Code = null, int? MemberCount = null,
    IReadOnlyList<int>? Assignees = null, int? Projects = null, int? Modules = null, int? OpenTasks = null, int? CriticalityScore = null,
    bool IsShared = false, bool NeedsReassignment = false);

/// <summary>Edge kinds: contains (project→module, module→task), assigned (employee→module/task), moduleDependency and
/// taskDependency (prerequisite → dependent, Approved only).</summary>
public sealed record GraphEdgeDto(string Source, string Target, string Kind, string? Status = null, bool IsBlocking = false,
    bool IsDelayedChain = false, bool IsLead = false);

public sealed record GraphCriticalEmployeeDto(int EmployeeId, string NodeId, string Name, int Score, int DownstreamModules, int DownstreamTasks,
    IReadOnlyList<string> Reasons);

public sealed record GraphSingleOwnerDto(string ModuleNodeId, string EmployeeNodeId, string Module, string Employee);

public sealed record GraphBottleneckDto(string NodeId, string Label, int DownstreamCount, string Reason);

public sealed record GraphInsightsDto(
    IReadOnlyList<GraphCriticalEmployeeDto> CriticalEmployees, IReadOnlyList<GraphSingleOwnerDto> SingleOwnerModules,
    IReadOnlyList<GraphBottleneckDto> Bottlenecks, IReadOnlyList<IReadOnlyList<string>> DelayedChains);

public sealed record GraphBuildResult(
    IReadOnlyList<GraphNodeDto> Nodes, IReadOnlyList<GraphEdgeDto> Edges, GraphInsightsDto Insights, int TotalNodes, bool Truncated, string? Message);

/// <summary>Builds the dependency graph from one or more projects' graph data (pure; Phase 2, Step 8). Approved dependencies only.</summary>
public static class DependencyGraphBuilder
{
    public const int DefaultNodeCap = 400;

    /// <summary>An employee counts as critical in the graph from this criticality score up (see <see cref="DependencyAnalyzer.CriticalEmployees"/>).</summary>
    public const int CriticalScoreThreshold = 5;

    public static GraphBuildResult Build(IReadOnlyList<ProjectGraphData> projects, GraphFilter filter, int nodeCap = DefaultNodeCap)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(filter);
        var nodes = new Dictionary<string, GraphNodeDto>(StringComparer.Ordinal);
        var edges = new List<GraphEdgeDto>();
        var critical = new Dictionary<int, GraphCriticalEmployeeDto>();
        var singleOwners = new List<GraphSingleOwnerDto>();
        var bottlenecks = new List<GraphBottleneckDto>();
        var chains = new List<IReadOnlyList<string>>();
        var delayed = new HashSet<(string, string)>();
        var employeeProjects = new Dictionary<int, HashSet<int>>();

        foreach (var g in projects)
        {
            var projectKey = "p:" + g.ProjectId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            nodes[projectKey] = new GraphNodeDto(projectKey, "project", g.ProjectId, g.ProjectId, null, g.ProjectCode + " · " + g.ProjectName,
                ProjectLabels.Of(g.ProjectStatus), ProgressCalculator.Weighted(g.Tasks.Select(t => new TaskProgressInput(TaskStatusOf(t.Status), (byte)t.ProgressPercent, t.EstimatedHours))),
                false, g.ProjectStatus == ProjectStatus.Blocked, false, 0, Code: g.ProjectCode);

            foreach (var m in g.Modules)
            {
                nodes[m.Key] = new GraphNodeDto(m.Key, "module", m.EntityId, g.ProjectId, m.EntityId, m.Label, m.Status, m.ProgressPercent, m.IsCritical,
                    m.IsBlocked, m.IsOverdue, 0, m.DueDate, MemberCount: g.ModuleMembers.Count(x => x.ModuleId == m.EntityId));
                edges.Add(new GraphEdgeDto(projectKey, m.Key, "contains"));
            }

            foreach (var t in g.Tasks)
            {
                nodes[t.Key] = new GraphNodeDto(t.Key, "task", t.EntityId, g.ProjectId, t.ModuleId, t.Label, t.Status, t.ProgressPercent, t.IsCritical,
                    t.IsBlocked, t.IsOverdue, 0, t.DueDate, Assignees: [.. g.TaskAssignees.Where(a => a.TaskId == t.EntityId).Select(a => a.EmployeeId)]);
                edges.Add(new GraphEdgeDto(ProjectGraphData.ModuleKey(t.ModuleId), t.Key, "contains"));
            }

            // Delayed chains: a blocked or overdue item and everything waiting for it.
            var projectBottlenecks = DependencyAnalyzer.Bottlenecks(g);
            var impactEdges = g.ImpactEdges();
            foreach (var b in projectBottlenecks)
            {
                var chain = DependencyGraph.Downstream(b.NodeKey, impactEdges).Where(k => g.Nodes[k].IsOpen).ToHashSet(StringComparer.Ordinal);
                chain.Add(b.NodeKey);
                chains.Add([b.NodeKey, .. chain.Where(k => k != b.NodeKey).Order(StringComparer.Ordinal)]);
                bottlenecks.Add(new GraphBottleneckDto(b.NodeKey, b.Label, b.DownstreamCount, b.Reason));
                foreach (var e in g.ModuleEdges.Select(e => (ProjectGraphData.ModuleKey(e.Prerequisite), ProjectGraphData.ModuleKey(e.Dependent)))
                             .Concat(g.TaskEdges.Select(e => (ProjectGraphData.TaskKey(e.Prerequisite), ProjectGraphData.TaskKey(e.Dependent)))))
                {
                    if (chain.Contains(e.Item1) && chain.Contains(e.Item2))
                    {
                        delayed.Add(e);
                    }
                }
            }

            foreach (var e in g.ModuleEdges)
            {
                edges.Add(DependencyEdge(g, ProjectGraphData.ModuleKey(e.Prerequisite), ProjectGraphData.ModuleKey(e.Dependent), "moduleDependency", delayed));
            }

            foreach (var e in g.TaskEdges)
            {
                edges.Add(DependencyEdge(g, ProjectGraphData.TaskKey(e.Prerequisite), ProjectGraphData.TaskKey(e.Dependent), "taskDependency", delayed));
            }

            foreach (var (moduleId, employeeId, isLead) in g.ModuleMembers)
            {
                edges.Add(new GraphEdgeDto(EmployeeKey(employeeId), ProjectGraphData.ModuleKey(moduleId), "assigned", IsLead: isLead));
                Track(employeeProjects, employeeId, g.ProjectId);
            }

            foreach (var (taskId, employeeId) in g.TaskAssignees)
            {
                edges.Add(new GraphEdgeDto(EmployeeKey(employeeId), ProjectGraphData.TaskKey(taskId), "assigned"));
                Track(employeeProjects, employeeId, g.ProjectId);
            }

            foreach (var c in DependencyAnalyzer.CriticalEmployees(g))
            {
                critical[c.EmployeeId] = critical.TryGetValue(c.EmployeeId, out var prev)
                    ? prev with { Score = prev.Score + c.Score, DownstreamModules = prev.DownstreamModules + c.DownstreamModules,
                        DownstreamTasks = prev.DownstreamTasks + c.DownstreamTasks, Reasons = [.. prev.Reasons, .. c.Reasons.Select(r => g.ProjectCode + ": " + r)] }
                    : new GraphCriticalEmployeeDto(c.EmployeeId, EmployeeKey(c.EmployeeId), c.Name, c.Score, c.DownstreamModules, c.DownstreamTasks,
                        [.. c.Reasons.Select(r => g.ProjectCode + ": " + r)]);
            }

            singleOwners.AddRange(DependencyAnalyzer.SingleOwnerModules(g)
                .Select(s => new GraphSingleOwnerDto(ProjectGraphData.ModuleKey(s.ModuleId), EmployeeKey(s.EmployeeId), s.Module, s.Employee)));
        }

        // Employee nodes, merged across projects.
        foreach (var g in projects)
        {
            foreach (var (id, person) in g.Employees)
            {
                var key = EmployeeKey(id);
                if (nodes.ContainsKey(key))
                {
                    continue;
                }

                var modules = projects.Sum(p => p.ModuleMembers.Count(m => m.EmployeeId == id));
                var openTasks = projects.Sum(p => p.TaskAssignees.Count(a => a.EmployeeId == id && p.Nodes[ProjectGraphData.TaskKey(a.TaskId)].IsOpen));
                var projectCount = employeeProjects.GetValueOrDefault(id)?.Count ?? 0;
                var score = critical.GetValueOrDefault(id)?.Score ?? 0;
                var openWork = openTasks + modules;
                nodes[key] = new GraphNodeDto(key, "employee", id, null, null, person.Name, person.Status.ToString(), null,
                    score >= CriticalScoreThreshold, false, false, 0, Code: person.Code, Projects: projectCount, Modules: modules, OpenTasks: openTasks,
                    CriticalityScore: score, IsShared: modules > 1 || projectCount > 1,
                    NeedsReassignment: openWork > 0 && person.Status is EmploymentStatus.Exited or EmploymentStatus.Suspended);
            }
        }

        var keep = Filter(nodes, edges, filter);
        var total = keep.Count;
        var (kept, truncated) = Cap(nodes, keep, edges, chains, nodeCap);
        var keptEdges = edges.Where(e => kept.Contains(e.Source) && kept.Contains(e.Target)).ToList();
        var layers = Layers(kept, keptEdges);

        var result = kept.Select(k => nodes[k] with { Layer = layers[k] })
            .OrderBy(n => KindOrder(n.Kind)).ThenBy(n => n.Layer).ThenBy(n => n.ProjectId).ThenBy(n => n.Label, StringComparer.Ordinal).ToList();
        var insights = new GraphInsightsDto(
            [.. critical.Values.Where(c => kept.Contains(c.NodeId)).OrderByDescending(c => c.Score).ThenBy(c => c.Name, StringComparer.Ordinal)],
            [.. singleOwners.Where(s => kept.Contains(s.ModuleNodeId))],
            [.. bottlenecks.Where(b => kept.Contains(b.NodeId)).OrderByDescending(b => b.DownstreamCount)],
            [.. chains.Where(c => kept.Contains(c[0])).Select(c => (IReadOnlyList<string>)[.. c.Where(kept.Contains)])]);
        var message = truncated
            ? $"The graph has {total} items; showing {kept.Count}. Narrow it with the project, module, employee or status filter to see everything."
            : total == 0 ? "Nothing matches these filters." : null;
        return new GraphBuildResult(result, keptEdges, insights, total, truncated, message);
    }

    /// <summary>
    /// Longest-path layering (Kahn's algorithm): each node sits one column right of its furthest predecessor. Nodes left over by a cycle
    /// (not expected: cycles are refused) keep the layer reached so far.
    /// </summary>
    public static Dictionary<string, int> LongestPathLayers(IEnumerable<string> nodes, IEnumerable<(string From, string To)> edges)
    {
        var layer = nodes.Distinct(StringComparer.Ordinal).ToDictionary(n => n, _ => 0, StringComparer.Ordinal);
        var list = edges.Where(e => layer.ContainsKey(e.From) && layer.ContainsKey(e.To) && e.From != e.To).Distinct().ToList();
        var indegree = layer.Keys.ToDictionary(k => k, k => list.Count(e => e.To == k), StringComparer.Ordinal);
        var next = list.ToLookup(e => e.From, e => e.To);
        var queue = new Queue<string>(indegree.Where(kv => kv.Value == 0).Select(kv => kv.Key).Order(StringComparer.Ordinal));
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            foreach (var m in next[n])
            {
                layer[m] = Math.Max(layer[m], layer[n] + 1);
                if (--indegree[m] == 0)
                {
                    queue.Enqueue(m);
                }
            }
        }

        return layer;
    }

    private static Dictionary<string, int> Layers(HashSet<string> kept, List<GraphEdgeDto> edges)
    {
        var structural = edges.Where(e => e.Kind != "assigned").Select(e => (e.Source, e.Target));
        var layers = LongestPathLayers(kept.Where(k => !k.StartsWith("e:", StringComparison.Ordinal)), structural);
        foreach (var e in kept.Where(k => k.StartsWith("e:", StringComparison.Ordinal)))
        {
            var attached = edges.Where(x => x.Source == e && layers.ContainsKey(x.Target)).Select(x => layers[x.Target]).ToList();
            layers[e] = attached.Count == 0 ? 0 : attached.Min();
        }

        return layers;
    }

    private static HashSet<string> Filter(Dictionary<string, GraphNodeDto> nodes, List<GraphEdgeDto> edges, GraphFilter filter)
    {
        IEnumerable<GraphNodeDto> work = nodes.Values.Where(n => n.Kind is "module" or "task");
        if (filter.ModuleId is { } moduleId)
        {
            var mk = ProjectGraphData.ModuleKey(moduleId);
            work = work.Where(n => n.Id == mk || n.ModuleId == moduleId);
        }

        if (filter.EmployeeId is { } employeeId)
        {
            var mine = edges.Where(e => e.Kind == "assigned" && e.Source == EmployeeKey(employeeId)).Select(e => e.Target).ToHashSet(StringComparer.Ordinal);
            work = work.Where(n => mine.Contains(n.Id));
        }

        work = filter.Status?.Trim().ToLowerInvariant() switch
        {
            "open" => work.Where(n => n.Status is not ("Completed" or "Cancelled")),
            "blocked" => work.Where(n => n.IsBlocked),
            "overdue" => work.Where(n => n.IsOverdue),
            "completed" => work.Where(n => n.Status == "Completed"),
            "critical" => work.Where(n => n.IsCritical),
            _ => work,
        };

        var keep = work.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var filtered = filter.ModuleId is not null || filter.EmployeeId is not null || !string.IsNullOrWhiteSpace(filter.Status);
        if (filtered)
        {
            // Context: direct prerequisites and dependents of the matching items.
            foreach (var e in edges.Where(e => e.Kind is "moduleDependency" or "taskDependency").ToList())
            {
                if (keep.Contains(e.Source) || keep.Contains(e.Target))
                {
                    keep.Add(e.Source);
                    keep.Add(e.Target);
                }
            }
        }

        // Parents: a task keeps its module, a module its project; projects without matches are shown only when unfiltered.
        foreach (var id in keep.ToList())
        {
            var n = nodes[id];
            if (n.Kind == "task" && n.ModuleId is { } m)
            {
                keep.Add(ProjectGraphData.ModuleKey(m));
            }
        }

        foreach (var id in keep.ToList())
        {
            keep.Add("p:" + nodes[id].ProjectId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (!filtered)
        {
            keep.UnionWith(nodes.Values.Where(n => n.Kind == "project").Select(n => n.Id));
        }

        // Employees working on what is kept (or the selected employee).
        foreach (var e in edges.Where(e => e.Kind == "assigned" && keep.Contains(e.Target)).ToList())
        {
            keep.Add(e.Source);
        }

        if (filter.EmployeeId is { } selected && nodes.ContainsKey(EmployeeKey(selected)))
        {
            keep.Add(EmployeeKey(selected));
        }

        return keep;
    }

    /// <summary>Above the cap, open tasks that are not blocked, overdue or on a delayed chain go first, then completed tasks, then the rest.</summary>
    private static (HashSet<string> Kept, bool Truncated) Cap(Dictionary<string, GraphNodeDto> nodes, HashSet<string> keep, List<GraphEdgeDto> edges,
        List<IReadOnlyList<string>> chains, int cap)
    {
        if (keep.Count <= cap)
        {
            return (keep, false);
        }

        var onChain = chains.SelectMany(c => c).ToHashSet(StringComparer.Ordinal);
        var ordered = keep.Select(k => nodes[k])
            .OrderBy(n => n.Kind switch
            {
                "project" => 0,
                "module" => 1,
                "task" when n.IsBlocked || n.IsOverdue || onChain.Contains(n.Id) => 2,
                "employee" => 3,
                "task" when n.Status is not ("Completed" or "Cancelled") => 4,
                _ => 5,
            })
            .ThenBy(n => n.Id, StringComparer.Ordinal)
            .Take(cap)
            .Select(n => n.Id);
        var kept = ordered.ToHashSet(StringComparer.Ordinal);

        // Drop employees left without any visible work.
        kept.RemoveWhere(k => k.StartsWith("e:", StringComparison.Ordinal) && !edges.Any(e => e.Source == k && kept.Contains(e.Target)));
        return (kept, true);
    }

    private static GraphEdgeDto DependencyEdge(ProjectGraphData g, string prerequisite, string dependent, string kind, HashSet<(string, string)> delayed) =>
        new(prerequisite, dependent, kind, "Approved", g.Nodes[prerequisite].IsOpen && g.Nodes[dependent].IsOpen, delayed.Contains((prerequisite, dependent)));

    private static void Track(Dictionary<int, HashSet<int>> map, int employeeId, int projectId)
    {
        if (!map.TryGetValue(employeeId, out var set))
        {
            map[employeeId] = set = [];
        }

        set.Add(projectId);
    }

    private static int KindOrder(string kind) => kind switch { "project" => 0, "module" => 1, "task" => 2, _ => 3 };

    /// <summary>Task status from its display label (labels come from <see cref="ProjectLabels"/>, i.e. the enum names with spaces).</summary>
    private static ProjectTaskStatus TaskStatusOf(string label) =>
        Enum.Parse<ProjectTaskStatus>(label.Replace(" ", string.Empty, StringComparison.Ordinal), ignoreCase: true);

    public static string EmployeeKey(int id) => "e:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
