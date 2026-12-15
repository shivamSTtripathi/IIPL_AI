namespace IIPL.Domain.Projects;

/// <summary>One finish-to-start edge: <see cref="Dependent"/> cannot start until <see cref="Prerequisite"/> is completed.</summary>
public readonly record struct DependencyEdge<T>(T Dependent, T Prerequisite) where T : notnull;

/// <summary>
/// Graph helpers for module and task dependencies (Phase 2, Step 7). Pure and iterative (no recursion), following the pattern of
/// <see cref="Organization.EmployeeHierarchy.WouldCreateCycle"/>. Cost is proportional to the edges passed in (one project).
/// </summary>
public static class DependencyGraph
{
    /// <summary>
    /// True when adding "<paramref name="dependent"/> depends on <paramref name="prerequisite"/>" would close a loop, i.e. the prerequisite
    /// already depends (directly or transitively) on the dependent. A self-dependency counts as a cycle.
    /// </summary>
    public static bool WouldCreateCycle<T>(T dependent, T prerequisite, IEnumerable<DependencyEdge<T>> edges) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(edges);
        var comparer = EqualityComparer<T>.Default;
        if (comparer.Equals(dependent, prerequisite))
        {
            return true;
        }

        // Walk "depends on" edges starting at the prerequisite; reaching the dependent means a cycle.
        return Reach(prerequisite, PrerequisitesOf(edges)).Contains(dependent);
    }

    /// <summary>Everything that waits, directly or transitively, for <paramref name="node"/> (the node itself excluded).</summary>
    public static IReadOnlySet<T> Downstream<T>(T node, IEnumerable<DependencyEdge<T>> edges) where T : notnull =>
        Reach(node, DependentsOf(edges));

    /// <summary>Downstream of several start nodes at once (start nodes are excluded unless another start node reaches them).</summary>
    public static IReadOnlySet<T> Downstream<T>(IEnumerable<T> nodes, IEnumerable<DependencyEdge<T>> edges) where T : notnull
    {
        var map = DependentsOf(edges);
        var result = new HashSet<T>();
        foreach (var node in nodes)
        {
            result.UnionWith(Reach(node, map));
        }

        return result;
    }

    /// <summary>Everything <paramref name="node"/> waits for, directly or transitively (the node itself excluded).</summary>
    public static IReadOnlySet<T> Upstream<T>(T node, IEnumerable<DependencyEdge<T>> edges) where T : notnull =>
        Reach(node, PrerequisitesOf(edges));

    private static Dictionary<T, List<T>> PrerequisitesOf<T>(IEnumerable<DependencyEdge<T>> edges) where T : notnull =>
        edges.GroupBy(e => e.Dependent).ToDictionary(g => g.Key, g => g.Select(e => e.Prerequisite).ToList());

    private static Dictionary<T, List<T>> DependentsOf<T>(IEnumerable<DependencyEdge<T>> edges) where T : notnull =>
        edges.GroupBy(e => e.Prerequisite).ToDictionary(g => g.Key, g => g.Select(e => e.Dependent).ToList());

    private static HashSet<T> Reach<T>(T start, Dictionary<T, List<T>> next) where T : notnull
    {
        var visited = new HashSet<T>();
        var stack = new Stack<T>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            if (!next.TryGetValue(stack.Pop(), out var neighbours))
            {
                continue;
            }

            foreach (var n in neighbours.Where(visited.Add))
            {
                stack.Push(n);
            }
        }

        visited.Remove(start);
        return visited;
    }
}
