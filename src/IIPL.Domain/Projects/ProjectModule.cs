using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Projects;

/// <summary>A functional part of a project (e.g. Authentication, Reporting) with its own team, deadline and status.</summary>
public sealed class ProjectModule : AuditableEntity
{
    private ProjectModule() { }

    public ProjectModule(int projectId, string name, string? description, string? responsibilities, ProjectPriority priority,
        DateOnly? startDate, DateOnly? dueDate, bool isCritical, int sortOrder)
    {
        ProjectId = projectId;
        Status = ModuleStatus.NotStarted;
        Update(name, description, responsibilities, priority, startDate, dueDate, isCritical, sortOrder);
    }

    public int ProjectId { get; private set; }
    public Project? Project { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? Responsibilities { get; private set; }
    public ProjectPriority Priority { get; private set; }
    public ModuleStatus Status { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateOnly? CompletedOn { get; private set; }

    /// <summary>Set explicitly by an authorized user; never inferred.</summary>
    public bool IsCritical { get; private set; }
    public int SortOrder { get; private set; }

    public bool IsClosed => Status is ModuleStatus.Completed or ModuleStatus.Cancelled;

    public bool IsOverdue(DateOnly today) => !IsClosed && DueDate is { } due && due < today;

    public void Update(string name, string? description, string? responsibilities, ProjectPriority priority,
        DateOnly? startDate, DateOnly? dueDate, bool isCritical, int sortOrder)
    {
        if (startDate.HasValue && dueDate.HasValue && dueDate.Value < startDate.Value)
        {
            throw new DomainException("Module due date cannot be before its start date.");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new DomainException("Unknown priority.");
        }

        if (sortOrder is < 0 or > 9999)
        {
            throw new DomainException("Sort order must be between 0 and 9999.");
        }

        Name = Guard.Required(name, nameof(Name), 150);
        Description = Guard.Optional(description, nameof(Description), 2000);
        Responsibilities = Guard.Optional(responsibilities, nameof(Responsibilities), 1000);
        Priority = priority;
        StartDate = startDate;
        DueDate = dueDate;
        IsCritical = isCritical;
        SortOrder = sortOrder;
    }

    /// <summary>Changes the status. Completing records the completion date; any other status clears it.</summary>
    public void ChangeStatus(ModuleStatus status, DateOnly today)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainException("Unknown module status.");
        }

        if (status == Status)
        {
            return;
        }

        CompletedOn = status == ModuleStatus.Completed ? today : null;
        Status = status;
    }
}

/// <summary>An employee's responsibility within a module. Released, never removed.</summary>
public sealed class ModuleMember : AuditableEntity
{
    private ModuleMember() { }

    public ModuleMember(int moduleId, int employeeId, string? responsibility, bool isModuleLead, DateOnly assignedOn)
    {
        ModuleId = moduleId;
        EmployeeId = employeeId;
        Responsibility = Guard.Optional(responsibility, nameof(Responsibility), 500);
        IsModuleLead = isModuleLead;
        AssignedOn = assignedOn;
    }

    public int ModuleId { get; private set; }
    public ProjectModule? Module { get; private set; }
    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public string? Responsibility { get; private set; }
    public bool IsModuleLead { get; private set; }
    public DateOnly AssignedOn { get; private set; }
    public DateOnly? ReleasedOn { get; private set; }

    public bool IsCurrent => ReleasedOn is null;

    public void Update(string? responsibility, bool isModuleLead)
    {
        if (!IsCurrent)
        {
            throw new DomainException("A released module assignment cannot be changed.");
        }

        Responsibility = Guard.Optional(responsibility, nameof(Responsibility), 500);
        IsModuleLead = isModuleLead;
    }

    public void Release(DateOnly releasedOn)
    {
        if (!IsCurrent)
        {
            return;
        }

        ReleasedOn = releasedOn < AssignedOn ? AssignedOn : releasedOn;
    }
}
