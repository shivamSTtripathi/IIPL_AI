using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Projects;

/// <summary>Project master record. Projects are never physically deleted; completed work is archived.</summary>
public sealed class Project : AuditableEntity
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 150;
    public const int TextMaxLength = 2000;

    private Project() { }

    public Project(
        string code,
        string name,
        string? description,
        string? objectives,
        int? departmentId,
        ProjectPriority priority,
        ProjectStatus status,
        DateOnly? startDate,
        DateOnly? expectedEndDate,
        bool isSampleData = false)
    {
        Update(code, name, description, objectives, departmentId, priority, startDate, expectedEndDate);
        Status = status;
        IsActive = true;
        NextTaskNumber = 1;
        IsSampleData = isSampleData;
    }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? Objectives { get; private set; }
    public int? DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public int? ProjectManagerEmployeeId { get; private set; }
    public Employee? ProjectManager { get; private set; }
    public ProjectPriority Priority { get; private set; }
    public ProjectStatus Status { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? ExpectedEndDate { get; private set; }
    public DateOnly? ActualEndDate { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTime? ArchivedAtUtc { get; private set; }

    /// <summary>Next per-project task number (e.g. DMS-12). Incremented under optimistic concurrency.</summary>
    public int NextTaskNumber { get; private set; }

    /// <summary>Bumped on every dependency change so concurrent edits to one project's graph conflict instead of racing.</summary>
    public int GraphRevision { get; private set; }

    /// <summary>True for development/demo data. Never created in production.</summary>
    public bool IsSampleData { get; private set; }

    public bool IsClosed => Status is ProjectStatus.Completed or ProjectStatus.Cancelled;

    public bool IsOverdue(DateOnly today) => !IsClosed && ExpectedEndDate is { } end && end < today;

    public void Update(
        string code,
        string name,
        string? description,
        string? objectives,
        int? departmentId,
        ProjectPriority priority,
        DateOnly? startDate,
        DateOnly? expectedEndDate)
    {
        EnsureNotArchived();
        if (startDate.HasValue && expectedEndDate.HasValue && expectedEndDate.Value < startDate.Value)
        {
            throw new DomainException("Expected completion date cannot be before the start date.");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new DomainException("Unknown priority.");
        }

        Code = Guard.Required(code, nameof(Code), CodeMaxLength).ToUpperInvariant();
        Name = Guard.Required(name, nameof(Name), NameMaxLength);
        Description = Guard.Optional(description, nameof(Description), TextMaxLength);
        Objectives = Guard.Optional(objectives, nameof(Objectives), TextMaxLength);
        DepartmentId = departmentId;
        Priority = priority;
        StartDate = startDate;
        ExpectedEndDate = expectedEndDate;
    }

    /// <summary>Changes the status. Completing records the actual end date; reopening clears it.</summary>
    public void ChangeStatus(ProjectStatus status, DateOnly today)
    {
        EnsureNotArchived();
        if (!Enum.IsDefined(status))
        {
            throw new DomainException("Unknown project status.");
        }

        if (status == Status)
        {
            return;
        }

        ActualEndDate = status is ProjectStatus.Completed or ProjectStatus.Cancelled ? today : null;
        Status = status;
    }

    public void SetManager(int? employeeId)
    {
        EnsureNotArchived();
        ProjectManagerEmployeeId = employeeId;
    }

    public void SetActive(bool isActive)
    {
        if (isActive && IsArchived)
        {
            throw new DomainException("Restore the archived project before activating it.");
        }

        IsActive = isActive;
    }

    /// <summary>Archives a completed or cancelled project. Archived projects are read-only and hidden from assignment.</summary>
    public void Archive(DateTime nowUtc)
    {
        if (IsArchived)
        {
            return;
        }

        if (!IsClosed)
        {
            throw new DomainException("Only completed or cancelled projects can be archived.");
        }

        IsArchived = true;
        IsActive = false;
        ArchivedAtUtc = nowUtc;
    }

    public void Restore()
    {
        if (!IsArchived)
        {
            return;
        }

        IsArchived = false;
        ArchivedAtUtc = null;
        IsActive = true;
    }

    /// <summary>Reserves the next task number for this project.</summary>
    public int AllocateTaskNumber()
    {
        EnsureNotArchived();
        return NextTaskNumber++;
    }

    public void TouchGraph() => GraphRevision++;

    private void EnsureNotArchived()
    {
        if (IsArchived)
        {
            throw new DomainException("Archived projects are read-only. Restore the project first.");
        }
    }
}
