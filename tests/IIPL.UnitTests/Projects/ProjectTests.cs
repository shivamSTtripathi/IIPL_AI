using IIPL.Application.Projects;
using IIPL.Domain.Common;
using IIPL.Domain.Projects;

namespace IIPL.UnitTests.Projects;

public sealed class ProjectTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static Project NewProject(ProjectStatus status = ProjectStatus.Planning, DateOnly? start = null, DateOnly? end = null) =>
        new("dms", "  DMS Application ", "Docs", null, null, ProjectPriority.High, status, start ?? Today, end ?? Today.AddDays(30));

    [Fact]
    public void New_project_is_active_with_normalized_code_and_first_task_number()
    {
        var p = NewProject();
        Assert.Equal("DMS", p.Code);
        Assert.Equal("DMS Application", p.Name);
        Assert.True(p.IsActive);
        Assert.False(p.IsArchived);
        Assert.Equal(1, p.NextTaskNumber);
    }

    [Fact]
    public void Expected_end_before_start_is_rejected()
    {
        Assert.Throws<DomainException>(() => NewProject(start: Today, end: Today.AddDays(-1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Name_is_required(string name)
    {
        Assert.Throws<DomainException>(() => new Project("X", name, null, null, null, ProjectPriority.Low, ProjectStatus.Planning, null, null));
    }

    [Fact]
    public void Completing_records_actual_end_date_and_reopening_clears_it()
    {
        var p = NewProject(ProjectStatus.InProgress);
        p.ChangeStatus(ProjectStatus.Completed, Today);
        Assert.Equal(Today, p.ActualEndDate);
        Assert.True(p.IsClosed);

        p.ChangeStatus(ProjectStatus.InProgress, Today.AddDays(1));
        Assert.Null(p.ActualEndDate);
        Assert.False(p.IsClosed);
    }

    [Fact]
    public void Only_closed_projects_can_be_archived_and_archived_projects_are_read_only()
    {
        var p = NewProject(ProjectStatus.InProgress);
        Assert.Throws<DomainException>(() => p.Archive(DateTime.UtcNow));

        p.ChangeStatus(ProjectStatus.Completed, Today);
        p.Archive(DateTime.UtcNow);
        Assert.True(p.IsArchived);
        Assert.False(p.IsActive);
        Assert.Throws<DomainException>(() => p.ChangeStatus(ProjectStatus.InProgress, Today));
        Assert.Throws<DomainException>(() => p.SetActive(true));
        Assert.Throws<DomainException>(() => p.Update("DMS", "New name", null, null, null, ProjectPriority.Low, null, null));

        p.Restore();
        Assert.False(p.IsArchived);
        Assert.True(p.IsActive);
    }

    [Fact]
    public void Overdue_only_while_open_and_past_expected_end()
    {
        var p = NewProject(ProjectStatus.InProgress, Today.AddDays(-30), Today.AddDays(-1));
        Assert.True(p.IsOverdue(Today));
        Assert.False(p.IsOverdue(Today.AddDays(-2)));

        p.ChangeStatus(ProjectStatus.Completed, Today);
        Assert.False(p.IsOverdue(Today));
    }

    [Fact]
    public void Task_numbers_are_allocated_sequentially()
    {
        var p = NewProject();
        Assert.Equal(1, p.AllocateTaskNumber());
        Assert.Equal(2, p.AllocateTaskNumber());
        Assert.Equal(3, p.NextTaskNumber);
    }

    [Fact]
    public void Member_release_keeps_history_and_cannot_happen_twice_or_before_assignment()
    {
        var m = new ProjectMember(1, 7, ProjectMemberRole.Member, "Upload API", Today);
        Assert.True(m.IsCurrent);
        Assert.Throws<DomainException>(() => m.Release(Today.AddDays(-1), null));

        m.Release(Today.AddDays(5), "Moved to HMS");
        Assert.False(m.IsCurrent);
        Assert.Equal(Today.AddDays(5), m.ReleasedOn);
        Assert.Equal("Moved to HMS", m.ReleaseReason);
        Assert.Throws<DomainException>(() => m.Release(Today.AddDays(6), null));
        Assert.Throws<DomainException>(() => m.Update(ProjectMemberRole.Lead, null));
    }

    [Fact]
    public void Self_dependencies_are_rejected()
    {
        Assert.Throws<DomainException>(() => new ModuleDependency(1, 5, 5, DependencyStatus.Approved, null, null));
        Assert.Throws<DomainException>(() => new TaskDependency(1, 9, 9, DependencyStatus.Approved, null, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24.5)]
    public void Work_update_hours_must_be_between_0_and_24(double hours)
    {
        Assert.Throws<DomainException>(() => new EmployeeWorkUpdate(1, Today, 1, null, null, (decimal)hours, "Work", null, null));
    }

    [Fact]
    public void Project_input_validator_rejects_bad_code_and_dates()
    {
        var validator = new ProjectInputValidator();
        var bad = new ProjectInput("D M S!", "Name", null, null, null, null, ProjectPriority.Medium, ProjectStatus.Planning, Today, Today.AddDays(-1));
        var result = validator.Validate(bad);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ProjectInput.Code));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ProjectInput.ExpectedEndDate));

        var good = bad with { Code = "DMS-2", ExpectedEndDate = Today.AddDays(10) };
        Assert.True(validator.Validate(good).IsValid);
    }

    [Fact]
    public void Member_validator_does_not_allow_manager_role_directly()
    {
        var validator = new ProjectMemberInputValidator();
        Assert.False(validator.Validate(new ProjectMemberInput(3, ProjectMemberRole.Manager, null, null)).IsValid);
        Assert.True(validator.Validate(new ProjectMemberInput(3, ProjectMemberRole.Lead, "Backend", null)).IsValid);
    }
}
