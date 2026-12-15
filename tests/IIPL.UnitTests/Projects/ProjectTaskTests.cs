using IIPL.Application.Projects;
using IIPL.Domain.Common;
using IIPL.Domain.Projects;

namespace IIPL.UnitTests.Projects;

public sealed class ProjectTaskTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static readonly DateTime Now = new(2026, 12, 14, 6, 0, 0, DateTimeKind.Utc);

    private static ProjectTask NewTask() => new(1, 2, 7, " Login API ", "JWT", ProjectPriority.High, Today, Today.AddDays(5), 8, 3);

    [Fact]
    public void New_task_is_in_backlog_with_zero_progress()
    {
        var t = NewTask();
        Assert.Equal("Login API", t.Title);
        Assert.Equal(ProjectTaskStatus.Backlog, t.Status);
        Assert.Equal(0, t.ProgressPercent);
        Assert.Null(t.StartedAtUtc);
    }

    [Theory]
    [InlineData(ProjectTaskStatus.Backlog, ProjectTaskStatus.Completed)]
    [InlineData(ProjectTaskStatus.ToDo, ProjectTaskStatus.UnderReview)]
    [InlineData(ProjectTaskStatus.Completed, ProjectTaskStatus.Blocked)]
    [InlineData(ProjectTaskStatus.Cancelled, ProjectTaskStatus.InProgress)]
    public void Invalid_transitions_are_not_allowed(ProjectTaskStatus from, ProjectTaskStatus to) => Assert.False(ProjectTask.CanMove(from, to));

    [Fact]
    public void Full_workflow_records_start_completion_and_reopen()
    {
        var t = NewTask();
        t.ChangeStatus(ProjectTaskStatus.ToDo, Now);
        t.ChangeStatus(ProjectTaskStatus.InProgress, Now.AddHours(1));
        Assert.Equal(Now.AddHours(1), t.StartedAtUtc);

        t.ChangeStatus(ProjectTaskStatus.UnderReview, Now.AddHours(2));
        t.ChangeStatus(ProjectTaskStatus.Completed, Now.AddHours(3));
        Assert.Equal(100, t.ProgressPercent);
        Assert.Equal(Now.AddHours(3), t.CompletedAtUtc);
        Assert.True(t.IsClosed);

        t.ChangeStatus(ProjectTaskStatus.InProgress, Now.AddHours(4));
        Assert.Null(t.CompletedAtUtc);
        Assert.Equal(90, t.ProgressPercent);
        Assert.Equal(Now.AddHours(1), t.StartedAtUtc);
    }

    [Fact]
    public void Blocking_needs_a_reason_and_unblocking_clears_it()
    {
        var t = NewTask();
        Assert.Throws<DomainException>(() => t.ChangeStatus(ProjectTaskStatus.Blocked, Now, " "));
        t.ChangeStatus(ProjectTaskStatus.Blocked, Now, "Waiting for schema");
        Assert.Equal("Waiting for schema", t.BlockedReason);

        t.ChangeStatus(ProjectTaskStatus.InProgress, Now);
        Assert.Null(t.BlockedReason);
        Assert.Throws<DomainException>(() => t.ChangeStatus(ProjectTaskStatus.Backlog, Now));
    }

    [Fact]
    public void Progress_starts_the_task_but_never_completes_it()
    {
        var t = NewTask();
        t.UpdateProgress(30, Now);
        Assert.Equal(ProjectTaskStatus.InProgress, t.Status);
        Assert.Equal(Now, t.StartedAtUtc);

        t.UpdateProgress(100, Now);
        Assert.Equal(ProjectTaskStatus.InProgress, t.Status);
        Assert.Throws<DomainException>(() => t.UpdateProgress(101, Now));

        t.ChangeStatus(ProjectTaskStatus.Cancelled, Now);
        Assert.Throws<DomainException>(() => t.UpdateProgress(50, Now));
    }

    [Fact]
    public void Overdue_only_for_open_tasks_past_due()
    {
        var t = new ProjectTask(1, 2, 1, "X", null, ProjectPriority.Low, Today.AddDays(-5), Today.AddDays(-1), null, null);
        Assert.True(t.IsOverdue(Today));
        t.ChangeStatus(ProjectTaskStatus.Cancelled, Now);
        Assert.False(t.IsOverdue(Today));
    }

    [Fact]
    public void Primary_flag_cannot_change_after_release()
    {
        var a = new TaskAssignment(1, 5, true, Today);
        a.SetPrimary(false);
        Assert.False(a.IsPrimary);
        a.Release(Today.AddDays(-3));
        Assert.Equal(Today, a.ReleasedOn);
        Assert.Throws<DomainException>(() => a.SetPrimary(true));
    }

    [Fact]
    public void Task_input_validator_rules()
    {
        var v = new TaskInputValidator();
        var bad = new TaskInput(1, 0, "", null, ProjectPriority.Medium, Today, Today.AddDays(-1), -2, null, ProjectTaskStatus.Completed);
        var result = v.Validate(bad);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(TaskInput.ModuleId));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(TaskInput.Title));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(TaskInput.DueDate));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(TaskInput.EstimatedHours));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(TaskInput.InitialStatus));
        Assert.True(v.Validate(bad with { ModuleId = 3, Title = "Login", DueDate = Today, EstimatedHours = 4, InitialStatus = ProjectTaskStatus.ToDo }).IsValid);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(24.25, false)]
    [InlineData(24, true)]
    [InlineData(0.25, true)]
    public void Work_update_hours_are_capped_at_24(double hours, bool valid)
    {
        var v = new WorkUpdateInputValidator();
        Assert.Equal(valid, v.Validate(new WorkUpdateInput(Today, 1, null, null, (decimal)hours, "Work", null, null)).IsValid);
    }

    [Fact]
    public void Task_key_and_labels()
    {
        Assert.Equal("DMS-12", ProjectTaskService.TaskKey("DMS", 12));
        Assert.Equal("Under review", ProjectLabels.Of(ProjectTaskStatus.UnderReview));
        Assert.Equal("To do", ProjectLabels.Of(ProjectTaskStatus.ToDo));
    }
}
