using System.Text;
using IIPL.Application.ProjectReports;
using IIPL.Application.Workload;
using IIPL.Domain.Organization;

namespace IIPL.UnitTests.Projects;

public sealed class WorkloadRulesTests
{
    private static readonly WorkloadOptions Limits = new();

    private static WorkloadEmployeeInput E(string name, int projects = 1, int modules = 1, int open = 3, decimal hours = 20, int critical = 0,
        EmploymentStatus status = EmploymentStatus.Active, int department = 1, int noEstimate = 0) =>
        new(name.GetHashCode(StringComparison.Ordinal), "C-" + name, name, department, "Dept " + department, status, projects, modules, critical, open, 0, 0,
            hours, noEstimate, 0);

    [Fact]
    public void Defaults_match_the_approved_design()
    {
        Assert.Equal(3, Limits.MaxActiveProjects);
        Assert.Equal(10, Limits.MaxOpenTasks);
        Assert.Equal(80m, Limits.MaxPendingHours);
        Assert.Equal("ProjectWorkload", WorkloadOptions.SectionName);
    }

    [Fact]
    public void Flags_follow_each_limit()
    {
        var busy = WorkloadRules.Evaluate(E("Busy", projects: 4, modules: 3, open: 11, hours: 81, critical: 1), Limits);
        Assert.Equal([WorkloadFlag.TooManyProjects, WorkloadFlag.MultipleModules, WorkloadFlag.ExcessiveOpenTasks, WorkloadFlag.ExcessivePendingHours,
            WorkloadFlag.HandlesCriticalModules], busy.Flags);
        Assert.Equal(WorkloadLevel.Overloaded, busy.Level);

        var atLimit = WorkloadRules.Evaluate(E("Edge", projects: 3, modules: 1, open: 10, hours: 80), Limits);
        Assert.Empty(atLimit.Flags); // "more than" the limit, not "at" it
        Assert.Equal(1m, atLimit.LoadRatio);
        Assert.Equal(WorkloadLevel.High, atLimit.Level);

        var idle = WorkloadRules.Evaluate(E("Idle", projects: 0, modules: 0, open: 0, hours: 0), Limits);
        Assert.Equal([WorkloadFlag.NoAssignments], idle.Flags);
        Assert.Equal(WorkloadLevel.Unassigned, idle.Level);

        var exited = WorkloadRules.Evaluate(E("Gone", open: 2, status: EmploymentStatus.Exited), Limits);
        Assert.Contains(WorkloadFlag.NeedsReassignment, exited.Flags);
        Assert.DoesNotContain(WorkloadFlag.NoAssignments, WorkloadRules.Evaluate(E("Gone2", 0, 0, 0, 0, status: EmploymentStatus.Exited), Limits).Flags);
    }

    [Fact]
    public void Load_ratio_is_the_highest_of_projects_tasks_and_hours()
    {
        Assert.Equal(0.5m, WorkloadRules.Ratio(E("a", projects: 1, open: 5, hours: 10), Limits));   // 5 / 10 tasks
        Assert.Equal(1.5m, WorkloadRules.Ratio(E("b", projects: 1, open: 1, hours: 120), Limits));  // 120 / 80 hours
        Assert.Equal(WorkloadLevel.Light, WorkloadRules.Evaluate(E("c", projects: 0, open: 1, hours: 2), Limits).Level);
        Assert.Equal(WorkloadLevel.Normal, WorkloadRules.Evaluate(E("d", projects: 1, open: 5, hours: 10), Limits).Level);
    }

    [Fact]
    public void Distribution_flags_a_department_with_uneven_open_tasks()
    {
        var people = new[]
        {
            E("A", open: 1), E("B", open: 1), E("C", open: 10),   // dept 1: avg 4, sd ≈ 4.24, cv ≈ 1.06 → uneven
            E("D", open: 4, department: 2), E("E", open: 5, department: 2), // dept 2: avg 4.5, cv ≈ 0.11
            E("F", open: 30, department: 2, status: EmploymentStatus.Exited), // left out
        };
        var d = WorkloadRules.Distribution(people, Limits);
        var one = d.Single(x => x.DepartmentId == 1);
        Assert.Equal(3, one.Employees);
        Assert.Equal(4m, one.AverageOpenTasks);
        Assert.Equal(4.24m, one.StandardDeviation);
        Assert.Equal(1.06m, one.CoefficientOfVariation);
        Assert.True(one.IsUneven);
        Assert.Equal("C", one.Busiest);
        Assert.Equal(1, one.MinOpenTasks);
        var two = d.Single(x => x.DepartmentId == 2);
        Assert.Equal(2, two.Employees);
        Assert.False(two.IsUneven);
    }

    [Fact]
    public void Insights_are_plain_sentences_and_say_when_there_is_nothing()
    {
        var single = new[] { new SingleOwnerModule(1, 2, "HMS", "Billing", true, 7, "Karan") };
        var analysis = WorkloadRules.Analyze([E("Busy", projects: 5, open: 12, hours: 90, noEstimate: 2), E("Idle", 0, 0, 0, 0)], single, Limits);
        Assert.Equal("Busy", analysis.Employees[0].Employee.Name);
        Assert.Contains(analysis.Insights, i => i.StartsWith("1 employee(s) have more than 10 open tasks", StringComparison.Ordinal) && i.Contains("Busy (12 tasks, 90 h)", StringComparison.Ordinal));
        Assert.Contains(analysis.Insights, i => i.Contains("more than 3 active projects: Busy (5 projects)", StringComparison.Ordinal));
        Assert.Contains(analysis.Insights, i => i.Contains("HMS Billing — only Karan (critical)", StringComparison.Ordinal));
        Assert.Contains(analysis.Insights, i => i.Contains("no project, module or task assignment: Idle", StringComparison.Ordinal));
        Assert.Contains(analysis.Insights, i => i.Contains("2 open task assignment(s) have no estimate", StringComparison.Ordinal));

        Assert.Equal(["No workload issues found with the current limits."], WorkloadRules.Analyze([E("Fine", modules: 1)], [], Limits).Insights);
    }
}

public sealed class ReportCalculationTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);

    [Fact]
    public void Days_late_counts_open_items_to_today_and_completed_items_to_their_completion()
    {
        Assert.Equal(5, ReportCalculations.DaysLate(new(2026, 12, 10), null, isOpen: true, Today));
        Assert.Null(ReportCalculations.DaysLate(new(2026, 12, 20), null, isOpen: true, Today));
        Assert.Equal(2, ReportCalculations.DaysLate(new(2026, 12, 1), new(2026, 12, 3), isOpen: false, Today));
        Assert.Null(ReportCalculations.DaysLate(new(2026, 12, 3), new(2026, 12, 3), isOpen: false, Today));
        Assert.Null(ReportCalculations.DaysLate(null, null, isOpen: true, Today));
        Assert.Null(ReportCalculations.DaysLate(new(2026, 12, 1), null, isOpen: false, Today)); // cancelled/closed without a date
    }

    [Fact]
    public void On_time_needs_a_due_date_and_a_completion_date()
    {
        Assert.True(ReportCalculations.OnTime(new(2026, 12, 10), new(2026, 12, 10)));
        Assert.False(ReportCalculations.OnTime(new(2026, 12, 10), new(2026, 12, 11)));
        Assert.Null(ReportCalculations.OnTime(null, new(2026, 12, 11)));
        Assert.Null(ReportCalculations.OnTime(new(2026, 12, 10), null));
    }

    [Fact]
    public void Period_defaults_to_the_last_n_days_or_all_time()
    {
        Assert.Equal((new DateOnly(2026, 11, 16), Today), ReportCalculations.Period(null, null, 30, Today));
        Assert.Equal(((DateOnly?)null, (DateOnly?)null), ReportCalculations.Period(null, null, 0, Today));
        Assert.Equal((new DateOnly(2026, 12, 1), Today), ReportCalculations.Period(new(2026, 12, 1), null, 30, Today));
        Assert.True(ReportCalculations.InPeriod(Today, null, null));
        Assert.False(ReportCalculations.InPeriod(new(2026, 11, 15), new(2026, 11, 16), Today));
        Assert.Equal(67, ReportCalculations.Percent(2, 3));
        Assert.Null(ReportCalculations.Percent(0, 0));
    }

    [Fact]
    public void Csv_is_branded_quoted_typed_and_safe_from_formula_injection()
    {
        var table = new ReportTable(
            "Task completion report",
            "Completed tasks summary",
            ["=InjectedFilter", "Project: DMS"],
            [new("Name"), new("Due", ReportValueKind.Date), new("Done", ReportValueKind.YesNo),
                new("Hours", ReportValueKind.Hours), new("Progress", ReportValueKind.Percent)],
            [["Sharma, \"Ravi\"", new DateOnly(2026, 12, 5), true, 7.5m, 40], ["=HYPERLINK(\"x\")", null, false, 0m, 0]],
            ["Sample note"],
            new DateTime(2026, 12, 16, 7, 15, 0, DateTimeKind.Utc));
        var bytes = ReportFormat.ToCsv(table);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        var expected = string.Join("\r\n",
            "Innovador Infotech Private Limited,IIPL Attendance Intelligence",
            "Report,Task completion report",
            "Description,Completed tasks summary",
            "Filters / Scope,'=InjectedFilter | Project: DMS",
            "Generated On,16-Dec-2026 12:45 PM IST",
            "Total Records,2",
            "",
            "Name,Due,Done,Hours,Progress",
            "\"Sharma, \"\"Ravi\"\"\",05-Dec-2026,Yes,7.5,40%",
            "\"'=HYPERLINK(\"\"x\"\")\",,No,0,0%",
            "",
            "Notes",
            "• Sample note",
            "",
            "Innovador Infotech Private Limited,IIPL Attendance Intelligence,Confidential — Internal Use Only",
            "");
        Assert.Equal(expected, text);
    }
}
