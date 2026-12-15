using IIPL.Application.Dependencies;
using IIPL.Domain.Common;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;

namespace IIPL.UnitTests.Projects;

public sealed class DependencyGraphTests
{
    private static DependencyEdge<int> E(int dependent, int prerequisite) => new(dependent, prerequisite);

    [Fact]
    public void Self_dependency_is_a_cycle() => Assert.True(DependencyGraph.WouldCreateCycle(1, 1, Array.Empty<DependencyEdge<int>>()));

    [Fact]
    public void Direct_reverse_edge_is_a_cycle() => Assert.True(DependencyGraph.WouldCreateCycle(1, 2, [E(2, 1)]));

    [Fact]
    public void Indirect_loop_is_a_cycle()
    {
        // 4 waits for 3, 3 waits for 2, 2 waits for 1: making 1 wait for 4 closes the loop.
        Assert.True(DependencyGraph.WouldCreateCycle(1, 4, [E(2, 1), E(3, 2), E(4, 3)]));
    }

    [Fact]
    public void Parallel_paths_and_diamonds_are_not_cycles()
    {
        // D waits for B and C, both wait for A; adding "D waits for A" is redundant, not circular.
        Assert.False(DependencyGraph.WouldCreateCycle(4, 1, [E(2, 1), E(3, 1), E(4, 2), E(4, 3)]));
        Assert.False(DependencyGraph.WouldCreateCycle(5, 4, [E(2, 1), E(3, 1), E(4, 2), E(4, 3)]));
    }

    [Fact]
    public void Existing_loops_in_data_do_not_hang_the_search() =>
        Assert.False(DependencyGraph.WouldCreateCycle(9, 1, [E(1, 2), E(2, 1)]));

    [Fact]
    public void Downstream_and_upstream_are_transitive_and_exclude_the_node()
    {
        DependencyEdge<int>[] edges = [E(2, 1), E(3, 2), E(4, 2), E(5, 9)];
        Assert.Equal([2, 3, 4], DependencyGraph.Downstream(1, edges).Order());
        Assert.Equal([1, 2], DependencyGraph.Upstream(3, edges).Order());
        Assert.Empty(DependencyGraph.Downstream(3, edges));
        Assert.Equal([2, 3, 4, 5], DependencyGraph.Downstream([1, 9], edges).Order());
    }
}

public sealed class DependencyEntityTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 5, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Approved_on_creation_records_the_approver()
    {
        var d = new TaskDependency(1, 2, 3, DependencyStatus.Approved, " note ", 7, Now);
        Assert.Equal(7, d.ApprovedByEmployeeId);
        Assert.Equal(Now, d.ApprovedAtUtc);
        Assert.Equal("note", d.Note);
    }

    [Fact]
    public void A_dependency_cannot_start_as_rejected() =>
        Assert.Throws<DomainException>(() => new ModuleDependency(1, 2, 3, DependencyStatus.Rejected, null, 7));

    [Fact]
    public void Proposals_can_be_approved_or_rejected_once()
    {
        var p = new ModuleDependency(1, 2, 3, DependencyStatus.Proposed, null, 7);
        Assert.Null(p.ApprovedByEmployeeId);
        p.Approve(8, Now);
        Assert.Equal(DependencyStatus.Approved, p.Status);
        Assert.Equal(8, p.ApprovedByEmployeeId);
        Assert.Throws<DomainException>(() => p.Approve(8, Now));
        Assert.Throws<DomainException>(() => p.Reject(8, Now, "no"));

        var r = new TaskDependency(1, 2, 3, DependencyStatus.Proposed, "needs login", 7);
        r.Reject(8, Now, "not needed");
        Assert.Equal(DependencyStatus.Rejected, r.Status);
        Assert.False(r.IsActive);
        Assert.Equal("needs login | Rejected: not needed", r.Note);
    }
}

public sealed class DependencyAnalyzerTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);

    // Modules: 1 Auth -> 2 Patient -> 3 Billing (each waits for the previous). Tasks: 10 in Auth (blocked, overdue, Neha),
    // 20 in Patient (Rohan), 30 in Billing (Karan, due in 3 days), 31 in Billing waits for task 20 (Karan).
    private static ProjectGraphData Graph(bool authDone = false)
    {
        GraphNode M(int id, string name, bool critical = false, bool open = true) =>
            new(ProjectGraphData.ModuleKey(id), DependencyKind.Module, id, id, name, open ? "In progress" : "Completed", open, false, false, critical, null, 0);
        GraphNode T(int id, int module, string name, bool open = true, bool blocked = false, DateOnly? due = null) =>
            new(ProjectGraphData.TaskKey(id), DependencyKind.Task, id, module, name, blocked ? "Blocked" : "To do", open, blocked,
                open && due < Today, false, due, 0);

        var nodes = new[]
        {
            M(1, "Auth", critical: true, open: !authDone), M(2, "Patient"), M(3, "Billing"),
            T(10, 1, "HMS-1 Login", open: !authDone, blocked: !authDone, due: Today.AddDays(-2)),
            T(20, 2, "HMS-2 Register"), T(30, 3, "HMS-3 Invoice", due: Today.AddDays(3)), T(31, 3, "HMS-4 Tariffs", due: Today.AddDays(20)),
        }.ToDictionary(n => n.Key);
        return new ProjectGraphData
        {
            ProjectId = 1, ProjectCode = "HMS", ProjectName = "HMS", ProjectIsArchived = false, Nodes = nodes,
            ModuleEdges = [new(2, 1), new(3, 2)],
            TaskEdges = [new(31, 20)],
            ModuleMembers = [(1, 100, true), (2, 200, false), (2, 300, false), (3, 300, true)],
            TaskAssignees = [(10, 100), (20, 200), (30, 300), (31, 300)],
            Employees = new Dictionary<int, (string, string, EmploymentStatus)>
            {
                [100] = ("Neha", "E1", EmploymentStatus.Active), [200] = ("Rohan", "E2", EmploymentStatus.Active), [300] = ("Karan", "E3", EmploymentStatus.Exited),
            },
        };
    }

    [Fact]
    public void Combined_edges_detect_cross_level_deadlocks()
    {
        var g = Graph();
        // Task 10 (in Auth) waiting for task 30 (in Billing) would deadlock: Billing waits for Patient, which waits for Auth.
        Assert.True(DependencyGraph.WouldCreateCycle(ProjectGraphData.TaskKey(10), ProjectGraphData.TaskKey(30), g.CombinedEdges()));
        Assert.False(DependencyGraph.WouldCreateCycle(ProjectGraphData.TaskKey(30), ProjectGraphData.TaskKey(10), g.CombinedEdges()));
    }

    [Fact]
    public void Blocked_overdue_task_with_dependents_is_the_bottleneck_and_its_chain_is_listed()
    {
        var b = Assert.Single(DependencyAnalyzer.Bottlenecks(Graph()));
        Assert.Equal("t:10", b.NodeKey);
        Assert.Equal("blocked and overdue, 6 item(s) waiting", b.Reason);
        Assert.Equal(["Neha"], b.Owners);
        Assert.Contains("Billing", b.Chain);
        Assert.Empty(DependencyAnalyzer.Bottlenecks(Graph(authDone: true)));
    }

    [Fact]
    public void Criticality_score_counts_downstream_items_sole_modules_and_critical_modules()
    {
        var critical = DependencyAnalyzer.CriticalEmployees(Graph());
        var neha = critical.Single(c => c.EmployeeId == 100);
        // Owned: task 10 and module Auth (lead). Waiting: Patient, Billing, tasks 20, 30, 31.
        Assert.Equal(2, neha.DownstreamModules);
        Assert.Equal(3, neha.DownstreamTasks);
        Assert.Equal(1, neha.SoleModules);
        Assert.Equal(1, neha.CriticalModules);
        Assert.Equal(5 + 3 + 2, neha.Score);
        Assert.Equal([100, 200, 300], critical.Select(c => c.EmployeeId));
        Assert.Equal(4, critical[1].Score); // Rohan: Patient, Billing, tasks 30 and 31 wait for task 20

        var karan = critical.Single(c => c.EmployeeId == 300);
        Assert.True(karan.NeedsReassignment);
        Assert.Equal(3, karan.Score); // sole member of Billing, nothing waits for Billing
    }

    [Fact]
    public void Single_owner_modules_shared_staff_and_people_others_wait_for()
    {
        var g = Graph();
        Assert.Equal(["Auth", "Billing"], DependencyAnalyzer.SingleOwnerModules(g).Select(m => m.Module).Order());
        Assert.Equal("Karan", Assert.Single(DependencyAnalyzer.SharedEmployees(g)).Name);
        var rohan = DependencyAnalyzer.RequiredByOthers(g).Single(r => r.EmployeeId == 200);
        Assert.Equal(["Karan"], rohan.WaitingEmployees);
        Assert.Equal(["Karan", "Rohan"], DependencyAnalyzer.RequiredByOthers(g).Single(r => r.EmployeeId == 100).WaitingEmployees);
        Assert.Equal("Neha", Assert.Single(DependencyAnalyzer.CriticalModuleMembers(g)).Name);
    }

    [Fact]
    public void Delay_impact_lists_held_up_items_and_due_dates_at_risk()
    {
        var impact = DependencyAnalyzer.DelayImpact(Graph(), 200, 5, Today);
        // Rohan's task 20 (no due date) slips to today + 5: Patient and Billing modules and tasks 30 and 31 are held up.
        Assert.Equal(["m:2", "m:3", "t:30", "t:31"], impact.Affected.Select(a => a.NodeKey).Order(StringComparer.Ordinal));
        var invoice = impact.Affected.Single(a => a.NodeKey == "t:30");
        Assert.Equal(Today.AddDays(5), invoice.EarliestStart);
        Assert.True(invoice.AtRisk);                                        // due in 3 days
        Assert.False(impact.Affected.Single(a => a.NodeKey == "t:31").AtRisk); // due in 20 days
        Assert.Equal(1, impact.AtRiskCount);
        Assert.Equal(["Karan"], impact.AffectedEmployees);

        // Neha's overdue task counts from today: 2 days keeps the invoice safe, 3 days puts it at risk.
        Assert.Equal(6, DependencyAnalyzer.DelayImpact(Graph(), 100, 2, Today).Affected.Count);
        Assert.False(DependencyAnalyzer.DelayImpact(Graph(), 100, 2, Today).Affected.Single(a => a.NodeKey == "t:30").AtRisk);
        Assert.True(DependencyAnalyzer.DelayImpact(Graph(), 100, 3, Today).Affected.Single(a => a.NodeKey == "t:30").AtRisk);
        Assert.Empty(DependencyAnalyzer.DelayImpact(Graph(), 300, 10, Today).Affected);
    }
}
