using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Projects;

/// <summary>
/// An employee's assignment to a project. Rows are released (ReleasedOn), never removed, so previous
/// assignments remain visible as history.
/// </summary>
public sealed class ProjectMember : AuditableEntity
{
    public const int ResponsibilityMaxLength = 500;

    private ProjectMember() { }

    public ProjectMember(int projectId, int employeeId, ProjectMemberRole role, string? responsibility, DateOnly assignedOn)
    {
        ProjectId = projectId;
        EmployeeId = employeeId;
        AssignedOn = assignedOn;
        Update(role, responsibility);
    }

    public int ProjectId { get; private set; }
    public Project? Project { get; private set; }
    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public ProjectMemberRole Role { get; private set; }
    public string? Responsibility { get; private set; }
    public DateOnly AssignedOn { get; private set; }
    public DateOnly? ReleasedOn { get; private set; }
    public string? ReleaseReason { get; private set; }

    public bool IsCurrent => ReleasedOn is null;

    public void Update(ProjectMemberRole role, string? responsibility)
    {
        if (!IsCurrent)
        {
            throw new DomainException("A released assignment cannot be changed.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainException("Unknown project role.");
        }

        Role = role;
        Responsibility = Guard.Optional(responsibility, nameof(Responsibility), ResponsibilityMaxLength);
    }

    public void Release(DateOnly releasedOn, string? reason)
    {
        if (!IsCurrent)
        {
            throw new DomainException("This assignment has already been released.");
        }

        if (releasedOn < AssignedOn)
        {
            throw new DomainException("Release date cannot be before the assignment date.");
        }

        ReleasedOn = releasedOn;
        ReleaseReason = Guard.Optional(reason, nameof(ReleaseReason), 300);
    }
}
