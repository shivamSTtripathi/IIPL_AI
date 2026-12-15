using IIPL.Application.ProjectMonitoring;
using IIPL.Domain.Projects;

namespace IIPL.UnitTests.Projects;

public sealed class WorkloadCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);

    private static MonitoredTask T(ProjectTaskStatus status, byte progress = 0, decimal? hours = null, DateOnly? due = null) => new(status, progress, hours, due);

    [Fact]
    public void Totals_split_tasks_by_status_and_count_only_open_overdue_tasks()
    {
        var totals = WorkloadCalculator.Totals(
        [
            T(ProjectTaskStatus.Backlog, due: Today.AddDays(-1)),
            T(ProjectTaskStatus.ToDo, due: Today),
            T(ProjectTaskStatus.InProgress, 40, due: Today.AddDays(-3)),
            T(ProjectTaskStatus.UnderReview, 90),
            T(ProjectTaskStatus.Blocked, due: Today.AddDays(-10)),
            T(ProjectTaskStatus.Completed, 100, due: Today.AddDays(-5)),
            T(ProjectTaskStatus.Cancelled, due: Today.AddDays(-5)),
        ], Today);

        Assert.Equal(new TaskTotals(7, 1, 2, 2, 1, 3, 1), totals);
        Assert.Equal(5, totals.Open);
        Assert.Equal(17, totals.CompletionPercent); // 1 of 6 non-cancelled
    }

    [Fact]
    public void Totals_without_tasks_have_no_completion_percent()
    {
        var totals = WorkloadCalculator.Totals([], Today);
        Assert.Equal(TaskTotals.Empty, totals);
        Assert.Null(totals.CompletionPercent);
        Assert.Null(WorkloadCalculator.Totals([T(ProjectTaskStatus.Cancelled)], Today).CompletionPercent);
    }

    [Fact]
    public void Workload_counts_remaining_estimated_hours_of_open_tasks_only()
    {
        var load = WorkloadCalculator.Workload(
        [
            T(ProjectTaskStatus.InProgress, 25, 8),   // 6 h left
            T(ProjectTaskStatus.ToDo, 0, 4),          // 4 h left
            T(ProjectTaskStatus.Blocked, 50, null),   // no estimate
            T(ProjectTaskStatus.Completed, 100, 20),  // closed: ignored
            T(ProjectTaskStatus.Cancelled, 0, 5),     // closed: ignored
        ]);

        Assert.Equal(new WorkloadFigures(3, 12m, 10m, 1), load);
    }

    [Fact]
    public void Progress_is_weighted_by_estimate_and_ignores_cancelled_tasks()
    {
        Assert.Null(WorkloadCalculator.Progress([]));
        Assert.Null(WorkloadCalculator.Progress([T(ProjectTaskStatus.Cancelled, 0, 4)]));
        // (100*6 + 0*2) / 8 = 75
        Assert.Equal(75, WorkloadCalculator.Progress([T(ProjectTaskStatus.Completed, 100, 6), T(ProjectTaskStatus.ToDo, 0, 2), T(ProjectTaskStatus.Cancelled, 0, 50)]));
    }

    [Theory]
    [InlineData(ProjectTaskStatus.Completed, false)]
    [InlineData(ProjectTaskStatus.Cancelled, false)]
    [InlineData(ProjectTaskStatus.Blocked, true)]
    [InlineData(ProjectTaskStatus.Backlog, true)]
    public void Open_status_excludes_completed_and_cancelled(ProjectTaskStatus status, bool open) =>
        Assert.Equal(open, WorkloadCalculator.IsOpen(status));
}
