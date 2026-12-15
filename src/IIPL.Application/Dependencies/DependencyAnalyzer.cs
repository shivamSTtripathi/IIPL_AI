using IIPL.Domain.Organization;
using IIPL.Domain.Projects;

namespace IIPL.Application.Dependencies;

public sealed record CriticalEmployeeDto(
    int EmployeeId, string Name, string Code, int DownstreamModules, int DownstreamTasks, int SoleModules, int CriticalModules, int Score,
    IReadOnlyList<string> Reasons, bool NeedsReassignment);

public sealed record EmployeeModuleLink(int EmployeeId, string Name, int ModuleId, string Module, bool IsLead);

public sealed record RequiredByOthersDto(int EmployeeId, string Name, int WaitingItems, IReadOnlyList<string> WaitingEmployees);

public sealed record SharedEmployeeDto(int EmployeeId, string Name, int ModulesInProject, IReadOnlyList<string> Modules);

public sealed record MultipleDependentTasksDto(int EmployeeId, string Name, IReadOnlyList<string> Tasks);

public sealed record SingleOwnerModuleDto(int ModuleId, string Module, int EmployeeId, string Employee, bool IsCritical, int DownstreamCount);

public sealed record BottleneckDto(
    string NodeKey, DependencyKind Kind, int EntityId, string Label, string Status, string Reason, int DownstreamCount,
    IReadOnlyList<string> Chain, IReadOnlyList<string> Owners);

public sealed record ImpactItemDto(
    string NodeKey, DependencyKind Kind, int EntityId, string Label, string Status, DateOnly? DueDate, DateOnly EarliestStart, bool AtRisk,
    IReadOnlyList<string> Owners);

public sealed record DelayImpactDto(
    int EmployeeId, string EmployeeName, int DelayDays, IReadOnlyList<string> DelayedItems, IReadOnlyList<ImpactItemDto> Affected,
    IReadOnlyList<string> AffectedEmployees)
{
    public int AtRiskCount => Affected.Count(a => a.AtRisk);
}

/// <summary>
/// Pure dependency analysis over one project's graph (Phase 2, Step 7). Uses Approved dependencies only; closures follow the impact
/// edges of <see cref="ProjectGraphData.ImpactEdges"/>, and only open (not completed or cancelled) items are counted as affected.
/// </summary>
public static class DependencyAnalyzer
{
    /// <summary>
    /// criticalityScore = distinct open downstream modules and tasks (other than their own) depending, transitively, on the open modules
    /// (lead or sole member) and open tasks (assignee) the employee owns, + 3 per open module where they are the only active member, + 2 per open critical
    /// module they belong to. Employees with a score of 0 are left out.
    /// </summary>
    public static List<CriticalEmployeeDto> CriticalEmployees(ProjectGraphData graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var edges = graph.ImpactEdges();
        var result = new List<CriticalEmployeeDto>();
        foreach (var (id, person) in graph.Employees)
        {
            var owned = OwnedOpenNodes(graph, id).ToHashSet(StringComparer.Ordinal);
            var downstream = DependencyGraph.Downstream(owned, edges).Where(k => graph.Nodes[k].IsOpen && !owned.Contains(k)).ToList();
            var openModules = graph.ModuleMembers.Where(m => m.EmployeeId == id && graph.Nodes[ProjectGraphData.ModuleKey(m.ModuleId)].IsOpen)
                .Select(m => graph.Nodes[ProjectGraphData.ModuleKey(m.ModuleId)]).ToList();
            var sole = openModules.Where(m => graph.ModuleMembers.Count(x => x.ModuleId == m.EntityId) == 1).ToList();
            var critical = openModules.Where(m => m.IsCritical).ToList();
            var downModules = downstream.Count(k => k.StartsWith("m:", StringComparison.Ordinal));
            var score = downstream.Count + (3 * sole.Count) + (2 * critical.Count);
            if (score == 0)
            {
                continue;
            }

            var reasons = new List<string>();
            if (downstream.Count > 0)
            {
                reasons.Add($"{downstream.Count} item(s) wait for their work");
            }

            reasons.AddRange(sole.Select(m => $"only member of {m.Label}"));
            reasons.AddRange(critical.Select(m => $"works on critical module {m.Label}"));
            result.Add(new CriticalEmployeeDto(id, person.Name, person.Code, downModules, downstream.Count - downModules, sole.Count, critical.Count, score,
                reasons, person.Status is EmploymentStatus.Exited or EmploymentStatus.Suspended));
        }

        return [.. result.OrderByDescending(r => r.Score).ThenBy(r => r.Name, StringComparer.Ordinal)];
    }

    public static List<EmployeeModuleLink> CriticalModuleMembers(ProjectGraphData graph) =>
        [.. graph.ModuleMembers.Select(m => (m, node: graph.Nodes[ProjectGraphData.ModuleKey(m.ModuleId)]))
            .Where(x => x.node.IsCritical && x.node.IsOpen)
            .Select(x => new EmployeeModuleLink(x.m.EmployeeId, Name(graph, x.m.EmployeeId), x.m.ModuleId, x.node.Label, x.m.IsLead))
            .OrderBy(x => x.Module, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.Ordinal)];

    /// <summary>Employees whose open work holds up open items owned by other people.</summary>
    public static List<RequiredByOthersDto> RequiredByOthers(ProjectGraphData graph)
    {
        var edges = graph.ImpactEdges();
        var result = new List<RequiredByOthersDto>();
        foreach (var id in graph.Employees.Keys)
        {
            var owned = OwnedOpenNodes(graph, id).ToHashSet(StringComparer.Ordinal);
            var downstream = DependencyGraph.Downstream(owned, edges).Where(k => graph.Nodes[k].IsOpen && !owned.Contains(k)).ToList();
            var others = downstream.SelectMany(k => graph.AssigneesOf(k)).Where(e => e != id).Distinct().Select(e => Name(graph, e))
                .Order(StringComparer.Ordinal).ToList();
            if (others.Count > 0)
            {
                result.Add(new RequiredByOthersDto(id, Name(graph, id), downstream.Count, others));
            }
        }

        return [.. result.OrderByDescending(r => r.WaitingEmployees.Count).ThenByDescending(r => r.WaitingItems).ThenBy(r => r.Name, StringComparer.Ordinal)];
    }

    /// <summary>Employees in two or more open modules of this project.</summary>
    public static List<SharedEmployeeDto> SharedEmployees(ProjectGraphData graph) =>
        [.. graph.ModuleMembers.Where(m => graph.Nodes[ProjectGraphData.ModuleKey(m.ModuleId)].IsOpen).GroupBy(m => m.EmployeeId)
            .Where(g => g.Count() > 1)
            .Select(g => new SharedEmployeeDto(g.Key, Name(graph, g.Key), g.Count(),
                [.. g.Select(m => graph.Nodes[ProjectGraphData.ModuleKey(m.ModuleId)].Label).Order(StringComparer.Ordinal)]))
            .OrderByDescending(x => x.ModulesInProject).ThenBy(x => x.Name, StringComparer.Ordinal)];

    /// <summary>Employees assigned to two or more open tasks that other items depend on.</summary>
    public static List<MultipleDependentTasksDto> MultipleDependentTasks(ProjectGraphData graph)
    {
        var edges = graph.ImpactEdges();
        var withDependents = graph.Tasks.Where(t => t.IsOpen && DependencyGraph.Downstream(t.Key, edges).Any(k => graph.Nodes[k].IsOpen))
            .Select(t => t.EntityId).ToHashSet();
        return [.. graph.TaskAssignees.Where(a => withDependents.Contains(a.TaskId)).GroupBy(a => a.EmployeeId).Where(g => g.Count() > 1)
            .Select(g => new MultipleDependentTasksDto(g.Key, Name(graph, g.Key),
                [.. g.Select(a => graph.Nodes[ProjectGraphData.TaskKey(a.TaskId)].Label).Order(StringComparer.Ordinal)]))
            .OrderByDescending(x => x.Tasks.Count).ThenBy(x => x.Name, StringComparer.Ordinal)];
    }

    /// <summary>Open modules that depend on exactly one active member.</summary>
    public static List<SingleOwnerModuleDto> SingleOwnerModules(ProjectGraphData graph)
    {
        var edges = graph.ImpactEdges();
        return [.. graph.Modules.Where(m => m.IsOpen)
            .Select(m => (m, members: graph.ModuleMembers.Where(x => x.ModuleId == m.EntityId).ToList()))
            .Where(x => x.members.Count == 1)
            .Select(x => new SingleOwnerModuleDto(x.m.EntityId, x.m.Label, x.members[0].EmployeeId, Name(graph, x.members[0].EmployeeId), x.m.IsCritical,
                DependencyGraph.Downstream(x.m.Key, edges).Count(k => graph.Nodes[k].IsOpen)))
            .OrderByDescending(x => x.IsCritical).ThenByDescending(x => x.DownstreamCount).ThenBy(x => x.Module, StringComparer.Ordinal)];
    }

    /// <summary>Blocked or overdue open items that other open items wait for, most dependents first, with their delayed chain.</summary>
    public static List<BottleneckDto> Bottlenecks(ProjectGraphData graph)
    {
        var edges = graph.ImpactEdges();
        var result = new List<BottleneckDto>();
        foreach (var node in graph.Nodes.Values.Where(n => n.IsOpen && (n.IsBlocked || n.IsOverdue)))
        {
            var chain = DependencyGraph.Downstream(node.Key, edges).Where(k => graph.Nodes[k].IsOpen).ToList();
            if (chain.Count == 0)
            {
                continue;
            }

            var reason = node.IsBlocked && node.IsOverdue ? "blocked and overdue" : node.IsBlocked ? "blocked" : "overdue";
            result.Add(new BottleneckDto(node.Key, node.Kind, node.EntityId, node.Label, node.Status, $"{reason}, {chain.Count} item(s) waiting",
                chain.Count, [.. chain.Select(k => graph.Nodes[k]).OrderBy(n => n.DueDate ?? DateOnly.MaxValue).ThenBy(n => n.Label, StringComparer.Ordinal).Select(n => n.Label)],
                [.. graph.AssigneesOf(node.Key).Distinct().Select(e => Name(graph, e)).Order(StringComparer.Ordinal)]));
        }

        return [.. result.OrderByDescending(b => b.DownstreamCount).ThenBy(b => b.Label, StringComparer.Ordinal)];
    }

    /// <summary>
    /// "What if this employee's open tasks are delayed by <paramref name="delayDays"/> days?" Each delayed task is assumed to finish at
    /// max(today, its due date) + delay; everything downstream cannot start before the latest such finish of what it waits for, and is
    /// at risk when its due date falls on or before that day.
    /// </summary>
    public static DelayImpactDto DelayImpact(ProjectGraphData graph, int employeeId, int delayDays, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(graph);
        delayDays = Math.Clamp(delayDays, 0, 365);
        var edges = graph.ImpactEdges();
        var delayed = graph.TaskAssignees.Where(a => a.EmployeeId == employeeId).Select(a => graph.Nodes[ProjectGraphData.TaskKey(a.TaskId)])
            .Where(n => n.IsOpen).DistinctBy(n => n.Key).ToList();

        var earliest = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        foreach (var task in delayed)
        {
            var finish = (task.DueDate is { } due && due > today ? due : today).AddDays(delayDays);
            foreach (var k in DependencyGraph.Downstream(task.Key, edges).Where(k => graph.Nodes[k].IsOpen))
            {
                earliest[k] = earliest.TryGetValue(k, out var e) && e > finish ? e : finish;
            }
        }

        var affected = earliest.Select(kv => graph.Nodes[kv.Key])
            .Select(n => new ImpactItemDto(n.Key, n.Kind, n.EntityId, n.Label, n.Status, n.DueDate, earliest[n.Key],
                n.DueDate is { } due && due <= earliest[n.Key], [.. graph.AssigneesOf(n.Key).Distinct().Select(e => Name(graph, e)).Order(StringComparer.Ordinal)]))
            .OrderByDescending(i => i.AtRisk).ThenBy(i => i.DueDate ?? DateOnly.MaxValue).ThenBy(i => i.Label, StringComparer.Ordinal).ToList();

        return new DelayImpactDto(employeeId, Name(graph, employeeId), delayDays, [.. delayed.Select(d => d.Label).Order(StringComparer.Ordinal)], affected,
            [.. affected.Where(a => a.Kind == DependencyKind.Task).SelectMany(a => a.Owners).Where(n => n != Name(graph, employeeId)).Distinct().Order(StringComparer.Ordinal)]);
    }

    /// <summary>Open tasks the employee is assigned to, plus open modules they lead or are the only active member of.</summary>
    public static IEnumerable<string> OwnedOpenNodes(ProjectGraphData graph, int employeeId)
    {
        ArgumentNullException.ThrowIfNull(graph);
        foreach (var a in graph.TaskAssignees.Where(a => a.EmployeeId == employeeId))
        {
            var key = ProjectGraphData.TaskKey(a.TaskId);
            if (graph.Nodes[key].IsOpen)
            {
                yield return key;
            }
        }

        foreach (var m in graph.ModuleMembers.Where(m => m.EmployeeId == employeeId))
        {
            var key = ProjectGraphData.ModuleKey(m.ModuleId);
            if (graph.Nodes[key].IsOpen && (m.IsLead || graph.ModuleMembers.Count(x => x.ModuleId == m.ModuleId) == 1))
            {
                yield return key;
            }
        }
    }

    private static string Name(ProjectGraphData graph, int employeeId) =>
        graph.Employees.TryGetValue(employeeId, out var e) ? e.Name : "#" + employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
