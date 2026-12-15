using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Projects;

/// <summary>
/// A unit of work inside a project module. Status workflow:
/// Backlog ⇄ ToDo → InProgress → UnderReview → Completed, with Blocked (reason required) and Cancelled reachable from any open status.
/// Completed and Cancelled tasks can only be reopened (the service limits reopening to managers).
/// Actual hours are not stored here: they are the sum of the employees' self-reported work updates.
/// </summary>
public sealed class ProjectTask : AuditableEntity
{
    private ProjectTask() { }

    public ProjectTask(int projectId, int moduleId, int taskNumber, string title, string? description, ProjectPriority priority,
        DateOnly? startDate, DateOnly? dueDate, decimal? estimatedHours, int? createdByEmployeeId)
    {
        ProjectId = projectId;
        ModuleId = moduleId;
        TaskNumber = taskNumber;
        Status = ProjectTaskStatus.Backlog;
        CreatedByEmployeeId = createdByEmployeeId;
        Update(title, description, priority, startDate, dueDate, estimatedHours, null);
    }

    public int ProjectId { get; private set; }
    public Project? Project { get; private set; }
    public int ModuleId { get; private set; }
    public ProjectModule? Module { get; private set; }
    public int TaskNumber { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public ProjectPriority Priority { get; private set; }
    public ProjectTaskStatus Status { get; private set; }
    public byte ProgressPercent { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateTime? StartedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public decimal? EstimatedHours { get; private set; }
    public string? BlockedReason { get; private set; }
    public string? Remarks { get; private set; }
    public int? CreatedByEmployeeId { get; private set; }

    public bool IsClosed => Status is ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled;

    public bool IsOverdue(DateOnly today) => !IsClosed && DueDate is { } due && due < today;

    private static readonly Dictionary<ProjectTaskStatus, ProjectTaskStatus[]> Transitions = new()
    {
        [ProjectTaskStatus.Backlog] = [ProjectTaskStatus.ToDo, ProjectTaskStatus.InProgress, ProjectTaskStatus.Blocked, ProjectTaskStatus.Cancelled],
        [ProjectTaskStatus.ToDo] = [ProjectTaskStatus.Backlog, ProjectTaskStatus.InProgress, ProjectTaskStatus.Blocked, ProjectTaskStatus.Cancelled],
        [ProjectTaskStatus.InProgress] = [ProjectTaskStatus.ToDo, ProjectTaskStatus.UnderReview, ProjectTaskStatus.Blocked, ProjectTaskStatus.Completed,
            ProjectTaskStatus.Cancelled],
        [ProjectTaskStatus.UnderReview] = [ProjectTaskStatus.InProgress, ProjectTaskStatus.Blocked, ProjectTaskStatus.Completed, ProjectTaskStatus.Cancelled],
        [ProjectTaskStatus.Blocked] = [ProjectTaskStatus.ToDo, ProjectTaskStatus.InProgress, ProjectTaskStatus.Cancelled],
        [ProjectTaskStatus.Completed] = [ProjectTaskStatus.InProgress],
        [ProjectTaskStatus.Cancelled] = [ProjectTaskStatus.Backlog, ProjectTaskStatus.ToDo],
    };

    /// <summary>Statuses reachable from <paramref name="from"/> in one step.</summary>
    public static IReadOnlyList<ProjectTaskStatus> NextStatuses(ProjectTaskStatus from) => Transitions.TryGetValue(from, out var next) ? next : [];

    public static bool CanMove(ProjectTaskStatus from, ProjectTaskStatus to) => NextStatuses(from).Contains(to);

    /// <summary>True when moving to <paramref name="to"/> starts work (the dependency check applies).</summary>
    public bool WouldStart(ProjectTaskStatus to) =>
        to is ProjectTaskStatus.InProgress && Status is ProjectTaskStatus.Backlog or ProjectTaskStatus.ToDo or ProjectTaskStatus.Blocked;

    /// <summary>Moves the task along the workflow. Blocking needs a reason; completing sets progress to 100 and the completion time.</summary>
    public void ChangeStatus(ProjectTaskStatus to, DateTime nowUtc, string? blockedReason = null)
    {
        if (to == Status)
        {
            if (to == ProjectTaskStatus.Blocked)
            {
                BlockedReason = Guard.Required(blockedReason, nameof(BlockedReason), 500);
            }

            return;
        }

        if (!CanMove(Status, to))
        {
            throw new DomainException($"A task cannot move from {Status} to {to}.");
        }

        if (to == ProjectTaskStatus.Blocked)
        {
            BlockedReason = Guard.Required(blockedReason, nameof(BlockedReason), 500);
        }
        else
        {
            BlockedReason = null;
        }

        if (to is ProjectTaskStatus.InProgress or ProjectTaskStatus.UnderReview or ProjectTaskStatus.Completed)
        {
            StartedAtUtc ??= nowUtc;
        }

        if (to == ProjectTaskStatus.Completed)
        {
            ProgressPercent = 100;
            CompletedAtUtc = nowUtc;
        }
        else
        {
            CompletedAtUtc = null;
            if (Status == ProjectTaskStatus.Completed && ProgressPercent == 100)
            {
                ProgressPercent = 90;
            }
        }

        Status = to;
    }

    /// <summary>
    /// Records progress on an open task. Reporting progress on a task that has not started moves it to In progress.
    /// 100% does not complete the task by itself: completion is an explicit step.
    /// </summary>
    public void UpdateProgress(int percent, DateTime nowUtc)
    {
        if (percent is < 0 or > 100)
        {
            throw new DomainException("Progress must be between 0 and 100.");
        }

        if (IsClosed)
        {
            throw new DomainException("Progress cannot be changed on a completed or cancelled task.");
        }

        if (percent > 0 && Status is ProjectTaskStatus.Backlog or ProjectTaskStatus.ToDo)
        {
            ChangeStatus(ProjectTaskStatus.InProgress, nowUtc);
        }

        ProgressPercent = (byte)percent;
    }

    public void Update(string title, string? description, ProjectPriority priority, DateOnly? startDate, DateOnly? dueDate,
        decimal? estimatedHours, string? remarks)
    {
        if (startDate.HasValue && dueDate.HasValue && dueDate.Value < startDate.Value)
        {
            throw new DomainException("Task due date cannot be before its start date.");
        }

        if (estimatedHours is < 0 or > 99999)
        {
            throw new DomainException("Estimated hours must be between 0 and 99999.");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new DomainException("Unknown priority.");
        }

        Title = Guard.Required(title, nameof(Title), 200);
        Description = Guard.Optional(description, nameof(Description), 4000);
        Priority = priority;
        StartDate = startDate;
        DueDate = dueDate;
        EstimatedHours = estimatedHours;
        Remarks = Guard.Optional(remarks, nameof(Remarks), 1000);
    }
}

/// <summary>An employee assigned to a task. Released, never removed.</summary>
public sealed class TaskAssignment : AuditableEntity
{
    private TaskAssignment() { }

    public TaskAssignment(int taskId, int employeeId, bool isPrimary, DateOnly assignedOn)
    {
        TaskId = taskId;
        EmployeeId = employeeId;
        IsPrimary = isPrimary;
        AssignedOn = assignedOn;
    }

    public int TaskId { get; private set; }
    public ProjectTask? Task { get; private set; }
    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public bool IsPrimary { get; private set; }
    public DateOnly AssignedOn { get; private set; }
    public DateOnly? ReleasedOn { get; private set; }

    public bool IsCurrent => ReleasedOn is null;

    public void SetPrimary(bool isPrimary)
    {
        if (!IsCurrent)
        {
            throw new DomainException("A released assignment cannot be changed.");
        }

        IsPrimary = isPrimary;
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
