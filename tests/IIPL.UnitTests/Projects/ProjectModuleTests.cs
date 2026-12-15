using IIPL.Application.Projects;
using IIPL.Domain.Common;
using IIPL.Domain.Projects;

namespace IIPL.UnitTests.Projects;

public sealed class ProjectModuleTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static ProjectModule NewModule(DateOnly? start = null, DateOnly? due = null) =>
        new(1, "  Authentication ", "Login", "Rohan: JWT", ProjectPriority.High, start ?? Today, due ?? Today.AddDays(20), isCritical: true, sortOrder: 10);

    [Fact]
    public void New_module_starts_not_started_with_trimmed_name()
    {
        var m = NewModule();
        Assert.Equal("Authentication", m.Name);
        Assert.Equal(ModuleStatus.NotStarted, m.Status);
        Assert.True(m.IsCritical);
        Assert.Null(m.CompletedOn);
    }

    [Fact]
    public void Due_date_before_start_and_bad_sort_order_are_rejected()
    {
        Assert.Throws<DomainException>(() => NewModule(Today, Today.AddDays(-1)));
        Assert.Throws<DomainException>(() => new ProjectModule(1, "X", null, null, ProjectPriority.Low, null, null, false, -1));
        Assert.Throws<DomainException>(() => new ProjectModule(1, " ", null, null, ProjectPriority.Low, null, null, false, 0));
    }

    [Fact]
    public void Completing_records_the_date_and_reopening_clears_it()
    {
        var m = NewModule();
        m.ChangeStatus(ModuleStatus.Completed, Today);
        Assert.Equal(Today, m.CompletedOn);
        Assert.True(m.IsClosed);

        m.ChangeStatus(ModuleStatus.InProgress, Today.AddDays(1));
        Assert.Null(m.CompletedOn);
        Assert.False(m.IsClosed);
    }

    [Fact]
    public void Overdue_only_when_open_and_past_due()
    {
        var m = NewModule(Today.AddDays(-10), Today.AddDays(-1));
        Assert.True(m.IsOverdue(Today));
        m.ChangeStatus(ModuleStatus.Cancelled, Today);
        Assert.False(m.IsOverdue(Today));
    }

    [Fact]
    public void Module_member_can_be_updated_until_released()
    {
        var mm = new ModuleMember(1, 7, "Upload API", isModuleLead: false, Today);
        mm.Update("Upload API and validation", isModuleLead: true);
        Assert.True(mm.IsModuleLead);
        Assert.Equal("Upload API and validation", mm.Responsibility);

        mm.Release(Today.AddDays(3));
        Assert.False(mm.IsCurrent);
        Assert.Throws<DomainException>(() => mm.Update(null, false));
    }

    [Fact]
    public void Progress_is_null_without_tasks_and_weighted_by_estimated_hours()
    {
        Assert.Null(ProgressCalculator.Weighted([]));
        Assert.Null(ProgressCalculator.Weighted([new TaskProgressInput(ProjectTaskStatus.Cancelled, 40, 8)]));

        // 8h at 50% and 2h completed -> (8*50 + 2*100) / 10 = 60
        Assert.Equal(60, ProgressCalculator.Weighted([
            new TaskProgressInput(ProjectTaskStatus.InProgress, 50, 8),
            new TaskProgressInput(ProjectTaskStatus.Completed, 30, 2),
            new TaskProgressInput(ProjectTaskStatus.Cancelled, 0, 100),
        ]));

        // Tasks without an estimate count as one hour each.
        Assert.Equal(25, ProgressCalculator.Weighted([
            new TaskProgressInput(ProjectTaskStatus.ToDo, 0, null),
            new TaskProgressInput(ProjectTaskStatus.InProgress, 50, null),
        ]));
    }

    [Fact]
    public void Module_input_validator_checks_name_dates_and_order()
    {
        var validator = new ModuleInputValidator();
        var bad = new ModuleInput("", null, null, ProjectPriority.Medium, Today, Today.AddDays(-2), false, 10000);
        var result = validator.Validate(bad);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ModuleInput.Name));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ModuleInput.DueDate));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ModuleInput.SortOrder));
        Assert.True(validator.Validate(bad with { Name = "Billing", DueDate = Today.AddDays(5), SortOrder = 20 }).IsValid);
    }

    [Fact]
    public void Module_labels_are_readable()
    {
        Assert.Equal("Not started", ProjectLabels.Of(ModuleStatus.NotStarted));
        Assert.Equal("On hold", ProjectLabels.Of(ModuleStatus.OnHold));
        Assert.Equal("Completed", ProjectLabels.Of(ModuleStatus.Completed));
    }
}
