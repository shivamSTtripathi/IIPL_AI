using IIPL.Domain.Common;

namespace IIPL.Domain.Projects;

/// <summary>"ModuleId cannot start until DependsOnModuleId is completed" (finish-to-start). Behaviour: Phase 2 Step 7.</summary>
public sealed class ModuleDependency : AuditableEntity
{
    private ModuleDependency() { }

    public ModuleDependency(int projectId, int moduleId, int dependsOnModuleId, DependencyStatus status, string? note, int? requestedByEmployeeId,
        DateTime? createdAtUtc = null)
    {
        if (moduleId == dependsOnModuleId)
        {
            throw new DomainException("A module cannot depend on itself.");
        }

        ProjectId = projectId;
        ModuleId = moduleId;
        DependsOnModuleId = dependsOnModuleId;
        Status = status;
        Note = Guard.Optional(note, nameof(Note), 300);
        RequestedByEmployeeId = requestedByEmployeeId;
        if (status == DependencyStatus.Approved)
        {
            ApprovedByEmployeeId = requestedByEmployeeId;
            ApprovedAtUtc = createdAtUtc;
        }
        else if (status != DependencyStatus.Proposed)
        {
            throw new DomainException("A new dependency is either proposed or approved.");
        }
    }

    public int ProjectId { get; private set; }
    public int ModuleId { get; private set; }
    public int DependsOnModuleId { get; private set; }
    public DependencyStatus Status { get; private set; }
    public string? Note { get; private set; }
    public int? RequestedByEmployeeId { get; private set; }
    public int? ApprovedByEmployeeId { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }

    public bool IsActive => Status != DependencyStatus.Rejected;

    /// <summary>Approves a proposal. Only proposals can be approved.</summary>
    public void Approve(int? approvedByEmployeeId, DateTime nowUtc)
    {
        if (Status != DependencyStatus.Proposed)
        {
            throw new DomainException("Only a proposed dependency can be approved.");
        }

        Status = DependencyStatus.Approved;
        ApprovedByEmployeeId = approvedByEmployeeId;
        ApprovedAtUtc = nowUtc;
    }

    /// <summary>Rejects a proposal; the reason is appended to the note.</summary>
    public void Reject(int? rejectedByEmployeeId, DateTime nowUtc, string? reason)
    {
        if (Status != DependencyStatus.Proposed)
        {
            throw new DomainException("Only a proposed dependency can be rejected.");
        }

        Status = DependencyStatus.Rejected;
        ApprovedByEmployeeId = rejectedByEmployeeId;
        ApprovedAtUtc = nowUtc;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            var text = string.IsNullOrWhiteSpace(Note) ? "Rejected: " + reason.Trim() : Note + " | Rejected: " + reason.Trim();
            Note = text.Length > 300 ? text[..300] : text;
        }
    }
}

/// <summary>"TaskId cannot start until DependsOnTaskId is completed" (finish-to-start). Behaviour: Phase 2 Step 7.</summary>
public sealed class TaskDependency : AuditableEntity
{
    private TaskDependency() { }

    public TaskDependency(int projectId, int taskId, int dependsOnTaskId, DependencyStatus status, string? note, int? requestedByEmployeeId,
        DateTime? createdAtUtc = null)
    {
        if (taskId == dependsOnTaskId)
        {
            throw new DomainException("A task cannot depend on itself.");
        }

        ProjectId = projectId;
        TaskId = taskId;
        DependsOnTaskId = dependsOnTaskId;
        Status = status;
        Note = Guard.Optional(note, nameof(Note), 300);
        RequestedByEmployeeId = requestedByEmployeeId;
        if (status == DependencyStatus.Approved)
        {
            ApprovedByEmployeeId = requestedByEmployeeId;
            ApprovedAtUtc = createdAtUtc;
        }
        else if (status != DependencyStatus.Proposed)
        {
            throw new DomainException("A new dependency is either proposed or approved.");
        }
    }

    public int ProjectId { get; private set; }
    public int TaskId { get; private set; }
    public int DependsOnTaskId { get; private set; }
    public DependencyStatus Status { get; private set; }
    public string? Note { get; private set; }
    public int? RequestedByEmployeeId { get; private set; }
    public int? ApprovedByEmployeeId { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }

    public bool IsActive => Status != DependencyStatus.Rejected;

    /// <summary>Approves a proposal. Only proposals can be approved.</summary>
    public void Approve(int? approvedByEmployeeId, DateTime nowUtc)
    {
        if (Status != DependencyStatus.Proposed)
        {
            throw new DomainException("Only a proposed dependency can be approved.");
        }

        Status = DependencyStatus.Approved;
        ApprovedByEmployeeId = approvedByEmployeeId;
        ApprovedAtUtc = nowUtc;
    }

    /// <summary>Rejects a proposal; the reason is appended to the note.</summary>
    public void Reject(int? rejectedByEmployeeId, DateTime nowUtc, string? reason)
    {
        if (Status != DependencyStatus.Proposed)
        {
            throw new DomainException("Only a proposed dependency can be rejected.");
        }

        Status = DependencyStatus.Rejected;
        ApprovedByEmployeeId = rejectedByEmployeeId;
        ApprovedAtUtc = nowUtc;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            var text = string.IsNullOrWhiteSpace(Note) ? "Rejected: " + reason.Trim() : Note + " | Rejected: " + reason.Trim();
            Note = text.Length > 300 ? text[..300] : text;
        }
    }
}
