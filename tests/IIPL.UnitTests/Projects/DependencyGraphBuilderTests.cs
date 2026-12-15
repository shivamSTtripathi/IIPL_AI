using System.Text.Json;
using IIPL.Application.Dependencies;
using IIPL.Application.ProjectGraph;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;

namespace IIPL.UnitTests.Projects;

public sealed class DependencyGraphBuilderTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // HMS: Authentication(1) -> Patient(2) -> Appointment(3) -> Billing(4); task 10 in Auth is blocked; task 40 in Billing.
    // Neha (100) works on Auth and Patient, Rohan (200) on Patient and Appointment, Karan (300) on Billing.
    private static ProjectGraphData Hms(int extraTasks = 0)
    {
        GraphNode M(int id, string name) => new(ProjectGraphData.ModuleKey(id), DependencyKind.Module, id, id, name, "Not started", true, false, false,
            id == 1, null, 0);
        GraphNode T(int id, int module, string name, bool blocked = false, string status = "To do") =>
            new(ProjectGraphData.TaskKey(id), DependencyKind.Task, id, module, name, blocked ? "Blocked" : status, status != "Completed", blocked, false, false,
                null, status == "Completed" ? 100 : 0, 4);
        var nodes = new List<GraphNode> { M(1, "Authentication"), M(2, "Patient Management"), M(3, "Appointment Management"), M(4, "Billing Management"),
            T(10, 1, "HMS-1 Login", blocked: true), T(40, 4, "HMS-2 Invoice"), T(41, 4, "HMS-3 Tariffs", status: "Completed") };
        nodes.AddRange(Enumerable.Range(1000, extraTasks).Select(i => T(i, 3, "HMS-x " + i)));
        return new ProjectGraphData
        {
            ProjectId = 2, ProjectCode = "HMS", ProjectName = "Hospital", ProjectIsArchived = false, ProjectStatus = ProjectStatus.InProgress,
            Nodes = nodes.ToDictionary(n => n.Key),
            ModuleEdges = [new(2, 1), new(3, 2), new(4, 3)],
            TaskEdges = [],
            ModuleMembers = [(1, 100, true), (2, 100, false), (2, 200, false), (3, 200, true), (4, 300, true)],
            TaskAssignees = [(10, 100), (40, 300)],
            Employees = new Dictionary<int, (string, string, EmploymentStatus)>
            {
                [100] = ("Neha Gupta", "E5", EmploymentStatus.Active), [200] = ("Rohan Das", "E6", EmploymentStatus.Active), [300] = ("Karan M", "E8", EmploymentStatus.Active),
            },
        };
    }

    [Fact]
    public void Longest_path_layering_puts_each_node_right_of_its_furthest_prerequisite()
    {
        var layers = DependencyGraphBuilder.LongestPathLayers(["a", "b", "c", "d", "x"], [("a", "b"), ("b", "c"), ("a", "c"), ("c", "d")]);
        Assert.Equal(0, layers["a"]);
        Assert.Equal(1, layers["b"]);
        Assert.Equal(2, layers["c"]); // a->c is shorter than a->b->c
        Assert.Equal(3, layers["d"]);
        Assert.Equal(0, layers["x"]);
    }

    [Fact]
    public void Hms_chain_reads_left_to_right_with_overlapping_employees()
    {
        var r = DependencyGraphBuilder.Build([Hms()], new GraphFilter());
        int L(string id) => r.Nodes.Single(n => n.Id == id).Layer;
        Assert.Equal(0, L("p:2"));
        Assert.True(L("m:1") < L("m:2") && L("m:2") < L("m:3") && L("m:3") < L("m:4"));

        var neha = r.Nodes.Single(n => n.Id == "e:100");
        Assert.True(neha.IsShared);
        Assert.Equal(2, neha.Modules);
        Assert.Equal(L("m:1"), neha.Layer); // leftmost item she works on
        Assert.True(r.Nodes.Single(n => n.Id == "e:200").IsShared);
        Assert.False(r.Nodes.Single(n => n.Id == "e:300").IsShared);

        var chainEdges = r.Edges.Where(e => e.Kind == "moduleDependency").ToList();
        Assert.Equal(3, chainEdges.Count);
        Assert.Contains(chainEdges, e => e.Source == "m:1" && e.Target == "m:2" && e.IsBlocking && e.IsDelayedChain);
        Assert.Contains(r.Edges, e => e.Kind == "assigned" && e.Source == "e:100" && e.Target == "m:1" && e.IsLead);
        Assert.Contains(r.Edges, e => e.Kind == "contains" && e.Source == "p:2" && e.Target == "m:1");

        var bottleneck = Assert.Single(r.Insights.Bottlenecks);
        Assert.Equal("t:10", bottleneck.NodeId);
        Assert.Equal("t:10", Assert.Single(r.Insights.DelayedChains)[0]);
        Assert.True(r.Nodes.Single(n => n.Id == "e:100").IsCritical); // her blocked login holds up the whole chain
        Assert.Equal("e:100", r.Insights.CriticalEmployees[0].NodeId);
        Assert.False(r.Truncated);
        Assert.Null(r.Message);
    }

    [Fact]
    public void Filters_keep_matches_their_direct_dependencies_parents_and_people()
    {
        var byModule = DependencyGraphBuilder.Build([Hms()], new GraphFilter(ModuleId: 3));
        // Appointment, its direct neighbours Patient and Billing (not their tasks), the project and the people on those modules.
        Assert.Equal(["e:100", "e:200", "e:300", "m:2", "m:3", "m:4", "p:2"],
            byModule.Nodes.Select(n => n.Id).Order(StringComparer.Ordinal));

        var byEmployee = DependencyGraphBuilder.Build([Hms()], new GraphFilter(EmployeeId: 300));
        Assert.Contains(byEmployee.Nodes, n => n.Id == "m:4");
        Assert.Contains(byEmployee.Nodes, n => n.Id == "t:40");
        Assert.Contains(byEmployee.Nodes, n => n.Id == "m:3"); // Billing waits for Appointment
        Assert.DoesNotContain(byEmployee.Nodes, n => n.Id == "m:1");

        var blocked = DependencyGraphBuilder.Build([Hms()], new GraphFilter(Status: "blocked"));
        Assert.Contains(blocked.Nodes, n => n.Id == "t:10");
        Assert.DoesNotContain(blocked.Nodes, n => n.Id == "t:40");

        var completed = DependencyGraphBuilder.Build([Hms()], new GraphFilter(Status: "completed"));
        Assert.Equal(["e:300", "m:4", "p:2", "t:41"], completed.Nodes.Select(n => n.Id).Order(StringComparer.Ordinal));

        var none = DependencyGraphBuilder.Build([Hms()], new GraphFilter(EmployeeId: 999));
        Assert.Empty(none.Nodes);
        Assert.Equal("Nothing matches these filters.", none.Message);
    }

    [Fact]
    public void Node_cap_drops_plain_open_tasks_first_and_says_to_narrow_the_filter()
    {
        var r = DependencyGraphBuilder.Build([Hms(extraTasks: 30)], new GraphFilter(), nodeCap: 20);
        Assert.True(r.Truncated);
        Assert.Equal(41, r.TotalNodes); // project, 4 modules, 33 tasks, 3 employees
        Assert.True(r.Nodes.Count <= 20);
        Assert.Contains("Narrow it", r.Message, StringComparison.Ordinal);
        Assert.Contains(r.Nodes, n => n.Id == "t:10");             // blocked task kept
        Assert.Equal(4, r.Nodes.Count(n => n.Kind == "module"));  // structure kept
        Assert.All(r.Edges, e => Assert.True(r.Nodes.Any(n => n.Id == e.Source) && r.Nodes.Any(n => n.Id == e.Target)));
    }

    [Fact]
    public void Json_shape_matches_the_design()
    {
        var r = DependencyGraphBuilder.Build([Hms()], new GraphFilter(ProjectId: 2));
        var json = JsonSerializer.Serialize(new { nodes = r.Nodes, edges = r.Edges, insights = r.Insights }, Web);
        using var doc = JsonDocument.Parse(json);
        var node = doc.RootElement.GetProperty("nodes").EnumerateArray().First(n => n.GetProperty("id").GetString() == "m:1");
        foreach (var p in new[] { "kind", "entityId", "projectId", "label", "status", "progress", "isCritical", "isBlocked", "isOverdue", "layer", "memberCount" })
        {
            Assert.True(node.TryGetProperty(p, out _), p);
        }

        var edge = doc.RootElement.GetProperty("edges").EnumerateArray().First(e => e.GetProperty("kind").GetString() == "moduleDependency");
        foreach (var p in new[] { "source", "target", "status", "isBlocking", "isDelayedChain" })
        {
            Assert.True(edge.TryGetProperty(p, out _), p);
        }

        var insights = doc.RootElement.GetProperty("insights");
        foreach (var p in new[] { "criticalEmployees", "singleOwnerModules", "bottlenecks", "delayedChains" })
        {
            Assert.True(insights.TryGetProperty(p, out _), p);
        }
    }
}
