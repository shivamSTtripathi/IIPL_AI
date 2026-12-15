namespace IIPL.Domain.Projects;

public enum ProjectStatus
{
    Planning = 1,
    NotStarted = 2,
    InProgress = 3,
    OnHold = 4,
    Blocked = 5,
    Completed = 6,
    Cancelled = 7,
}

/// <summary>Priority of a project, module or task.</summary>
public enum ProjectPriority
{
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4,
}

public enum ModuleStatus
{
    NotStarted = 1,
    InProgress = 2,
    OnHold = 3,
    Blocked = 4,
    Completed = 5,
    Cancelled = 6,
}

/// <summary>Status of a project task (named to avoid a clash with System.Threading.Tasks.TaskStatus).</summary>
public enum ProjectTaskStatus
{
    Backlog = 1,
    ToDo = 2,
    InProgress = 3,
    UnderReview = 4,
    Blocked = 5,
    Completed = 6,
    Cancelled = 7,
}

public enum ProjectMemberRole
{
    Manager = 1,
    Lead = 2,
    Member = 3,
    Reviewer = 4,
    Observer = 5,
}

/// <summary>Dependencies are never inferred: they are proposed or created by people and approved by authorized users.</summary>
public enum DependencyStatus
{
    Proposed = 1,
    Approved = 2,
    Rejected = 3,
}

public enum ProjectActivityType
{
    ProjectCreated = 1,
    ProjectUpdated = 2,
    StatusChanged = 3,
    Activated = 4,
    Deactivated = 5,
    Archived = 6,
    Restored = 7,
    ManagerChanged = 8,
    MemberAdded = 9,
    MemberUpdated = 10,
    MemberReleased = 11,
    ModuleCreated = 20,
    ModuleUpdated = 21,
    ModuleStatusChanged = 22,
    ModuleMemberAdded = 23,
    ModuleMemberReleased = 24,
    TaskCreated = 30,
    TaskUpdated = 31,
    TaskAssigned = 32,
    TaskUnassigned = 33,
    TaskStatusChanged = 34,
    ProgressUpdated = 35,
    WorkUpdateSubmitted = 36,
    BlockerReported = 37,
    Comment = 38,
    DependencyAdded = 40,
    DependencyApproved = 41,
    DependencyRejected = 42,
    DependencyRemoved = 43,
}
