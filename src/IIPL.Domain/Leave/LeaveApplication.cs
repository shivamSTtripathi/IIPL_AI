using IIPL.Domain.Common;

namespace IIPL.Domain.Leave;

/// <summary>
/// A leave request. Its state changes only through the methods below, which enforce the workflow:
/// Pending → Approved / Rejected / Cancelled; Approved → Cancelled; Rejected → Approved (Super Admin override only).
/// Nobody can decide their own application.
/// </summary>
public sealed class LeaveApplication : AuditableEntity
{
    public const int ReasonMaxLength = 1000;
    public const int RemarksMaxLength = 1000;

    private readonly List<LeaveApplicationDay> _days = [];

    private LeaveApplication() { }

    public LeaveApplication(
        string applicationNumber,
        int employeeId,
        int? applicantUserId,
        int leaveTypeId,
        DateOnly startDate,
        LeaveSession startSession,
        DateOnly endDate,
        LeaveSession endSession,
        LeaveDayPlan plan,
        string reason,
        string? emergencyContact,
        string? additionalRemarks,
        LeaveRouteTier routeTier,
        int? submittedByUserId,
        DateTime submittedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Slots.Count == 0 || plan.Slots[0].Date != startDate || plan.Slots[^1].Date != endDate)
        {
            throw new DomainException("The day plan does not match the requested dates.");
        }

        if (plan.ChargeableDays <= 0)
        {
            throw new DomainException("The selected dates contain no chargeable leave days (only weekly offs or holidays).");
        }

        if (!Enum.IsDefined(routeTier))
        {
            throw new DomainException("Unknown approval tier.");
        }

        ApplicationNumber = Guard.Required(applicationNumber, nameof(ApplicationNumber), 30);
        EmployeeId = employeeId;
        ApplicantUserId = applicantUserId;
        LeaveTypeId = leaveTypeId;
        StartDate = startDate;
        StartSession = startSession;
        EndDate = endDate;
        EndSession = endSession;
        CalendarDays = plan.CalendarDays;
        ChargeableDays = plan.ChargeableDays;
        Reason = Guard.Required(reason, nameof(Reason), ReasonMaxLength);
        EmergencyContact = Guard.Optional(emergencyContact, nameof(EmergencyContact), 150);
        AdditionalRemarks = Guard.Optional(additionalRemarks, nameof(AdditionalRemarks), RemarksMaxLength);
        RouteTier = routeTier;
        SubmittedByUserId = submittedByUserId;
        SubmittedAtUtc = submittedAtUtc;
        Status = LeaveStatus.Pending;
        foreach (var slot in plan.Slots)
        {
            _days.Add(new LeaveApplicationDay(this, slot));
        }
    }

    public string ApplicationNumber { get; private set; } = string.Empty;
    public int EmployeeId { get; private set; }

    /// <summary>Login of the applicant when submitted (null for employees without a login). Used to block self-decisions.</summary>
    public int? ApplicantUserId { get; private set; }

    public int LeaveTypeId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public LeaveSession StartSession { get; private set; }
    public DateOnly EndDate { get; private set; }
    public LeaveSession EndSession { get; private set; }
    public int CalendarDays { get; private set; }
    public decimal ChargeableDays { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? EmergencyContact { get; private set; }
    public string? AdditionalRemarks { get; private set; }
    public LeaveStatus Status { get; private set; }
    public LeaveRouteTier RouteTier { get; private set; }

    /// <summary>Who submitted it: the applicant, or HR when recording leave on the employee's behalf.</summary>
    public int? SubmittedByUserId { get; private set; }

    public DateTime SubmittedAtUtc { get; private set; }
    public int? DecidedByUserId { get; private set; }
    public DateTime? DecidedAtUtc { get; private set; }
    public string? DecisionRemarks { get; private set; }
    public int? CancelledByUserId { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }

    public IReadOnlyList<LeaveApplicationDay> Days => _days;

    public int Year => StartDate.Year;

    public bool IsDecidedBy(int userId) => DecidedByUserId == userId;

    public void Approve(int deciderUserId, int? deciderEmployeeId, string? remarks, DateTime nowUtc)
    {
        EnsureNotSelf(deciderUserId, deciderEmployeeId);
        EnsureStatus(LeaveStatus.Pending, "approved");
        Status = LeaveStatus.Approved;
        Decide(deciderUserId, remarks, nowUtc);
    }

    public void Reject(int deciderUserId, int? deciderEmployeeId, string remarks, DateTime nowUtc)
    {
        EnsureNotSelf(deciderUserId, deciderEmployeeId);
        EnsureStatus(LeaveStatus.Pending, "rejected");
        if (string.IsNullOrWhiteSpace(remarks))
        {
            throw new DomainException("Remarks are required when rejecting a leave application.");
        }

        Status = LeaveStatus.Rejected;
        Decide(deciderUserId, remarks, nowUtc);
        SetDaysActive(false);
    }

    /// <summary>The applicant withdraws a pending application.</summary>
    public void CancelPending(int userId, string? reason, DateTime nowUtc)
    {
        EnsureStatus(LeaveStatus.Pending, "cancelled");
        MarkCancelled(userId, reason, nowUtc);
    }

    /// <summary>HR / Super Admin cancel approved leave (remarks required). The caller restores the balance.</summary>
    public void CancelApproved(int userId, int? employeeId, string reason, DateTime nowUtc)
    {
        EnsureNotSelf(userId, employeeId);
        EnsureStatus(LeaveStatus.Approved, "cancelled");
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("A reason is required to cancel approved leave.");
        }

        MarkCancelled(userId, reason, nowUtc);
    }

    /// <summary>Super Admin override: a rejected application becomes approved. The days become active again.</summary>
    public void OverrideRejectedToApproved(int deciderUserId, int? deciderEmployeeId, string remarks, DateTime nowUtc)
    {
        EnsureNotSelf(deciderUserId, deciderEmployeeId);
        EnsureStatus(LeaveStatus.Rejected, "overridden");
        if (string.IsNullOrWhiteSpace(remarks))
        {
            throw new DomainException("Remarks are required for an override.");
        }

        Status = LeaveStatus.Approved;
        Decide(deciderUserId, remarks, nowUtc);
        SetDaysActive(true);
    }

    /// <summary>Super Admin override: send a pending application to the other approval tier.</summary>
    public void Reroute(LeaveRouteTier tier)
    {
        EnsureStatus(LeaveStatus.Pending, "re-routed");
        if (!Enum.IsDefined(tier) || tier == RouteTier)
        {
            throw new DomainException("Choose a different approval tier.");
        }

        RouteTier = tier;
    }

    private void Decide(int userId, string? remarks, DateTime nowUtc)
    {
        DecidedByUserId = userId;
        DecidedAtUtc = nowUtc;
        DecisionRemarks = Guard.Optional(remarks, nameof(DecisionRemarks), RemarksMaxLength);
    }

    private void MarkCancelled(int userId, string? reason, DateTime nowUtc)
    {
        Status = LeaveStatus.Cancelled;
        CancelledByUserId = userId;
        CancelledAtUtc = nowUtc;
        CancellationReason = Guard.Optional(reason, nameof(CancellationReason), RemarksMaxLength);
        SetDaysActive(false);
    }

    private void EnsureNotSelf(int userId, int? employeeId)
    {
        if ((ApplicantUserId.HasValue && ApplicantUserId.Value == userId) || (employeeId.HasValue && employeeId.Value == EmployeeId))
        {
            throw new DomainException("You cannot decide your own leave application.");
        }
    }

    private void EnsureStatus(LeaveStatus expected, string verb)
    {
        if (Status != expected)
        {
            throw new DomainException($"This application is {Status.ToString().ToLowerInvariant()} and cannot be {verb}.");
        }
    }

    private void SetDaysActive(bool active)
    {
        foreach (var day in _days)
        {
            day.SetActive(active);
        }
    }
}

/// <summary>
/// One half-day of an application. A filtered unique index on (EmployeeId, Date, Half) over active rows makes the database itself
/// refuse overlapping pending/approved leave, including half-days.
/// </summary>
public sealed class LeaveApplicationDay : Entity<long>
{
    private LeaveApplicationDay() { }

    internal LeaveApplicationDay(LeaveApplication application, LeaveDaySlot slot)
    {
        Application = application;
        EmployeeId = application.EmployeeId;
        Date = slot.Date;
        Half = slot.Half;
        IsChargeable = slot.IsChargeable;
        NonChargeableReason = slot.Reason;
        IsActive = true;
    }

    public int LeaveApplicationId { get; private set; }
    public LeaveApplication? Application { get; private set; }
    public int EmployeeId { get; private set; }
    public DateOnly Date { get; private set; }
    public DayHalf Half { get; private set; }
    public bool IsChargeable { get; private set; }
    public NonChargeableReason NonChargeableReason { get; private set; }

    /// <summary>False once the application is rejected or cancelled, which frees the dates for a new application.</summary>
    public bool IsActive { get; private set; }

    internal void SetActive(bool active) => IsActive = active;
}

/// <summary>Append-only history of everything that happened to an application.</summary>
public sealed class LeaveApprovalAction : Entity<long>
{
    private LeaveApprovalAction() { }

    public LeaveApprovalAction(int leaveApplicationId, LeaveApprovalActionType action, LeaveStatus? fromStatus, LeaveStatus toStatus,
        int? actorUserId, int? actorEmployeeId, string? actorName, string? remarks, DateTime occurredAtUtc, string? ipAddress)
    {
        LeaveApplicationId = leaveApplicationId;
        Action = action;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        ActorUserId = actorUserId;
        ActorEmployeeId = actorEmployeeId;
        ActorName = Guard.Optional(actorName, nameof(ActorName), 150);
        Remarks = Guard.Optional(remarks, nameof(Remarks), LeaveApplication.RemarksMaxLength);
        OccurredAtUtc = occurredAtUtc;
        IpAddress = Guard.Optional(ipAddress, nameof(IpAddress), 64);
    }

    public int LeaveApplicationId { get; private set; }
    public LeaveApprovalActionType Action { get; private set; }
    public LeaveStatus? FromStatus { get; private set; }
    public LeaveStatus ToStatus { get; private set; }
    public int? ActorUserId { get; private set; }
    public int? ActorEmployeeId { get; private set; }
    public string? ActorName { get; private set; }
    public string? Remarks { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
    public string? IpAddress { get; private set; }
}

/// <summary>Supporting document. Stored outside wwwroot under an opaque key; only streamed through an authorized action.</summary>
public sealed class LeaveAttachment : AuditableEntity
{
    private LeaveAttachment() { }

    public LeaveAttachment(int leaveApplicationId, string originalFileName, string storageKey, string contentType, long sizeBytes, string sha256,
        int scanStatus, int? uploadedByUserId)
    {
        if (sizeBytes <= 0)
        {
            throw new DomainException("Empty files cannot be attached.");
        }

        LeaveApplicationId = leaveApplicationId;
        OriginalFileName = Guard.Required(Path.GetFileName(originalFileName), nameof(OriginalFileName), 255);
        StorageKey = Guard.Required(storageKey, nameof(StorageKey), 200);
        ContentType = Guard.Required(contentType, nameof(ContentType), 100);
        SizeBytes = sizeBytes;
        Sha256 = Guard.Required(sha256, nameof(Sha256), 64);
        ScanStatus = scanStatus;
        UploadedByUserId = uploadedByUserId;
    }

    public int LeaveApplicationId { get; private set; }
    public string OriginalFileName { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;

    /// <summary>Malware scan result (same values as the Teams attachment scanner: 0 skipped, 1 clean, 2 quarantined).</summary>
    public int ScanStatus { get; private set; }

    public int? UploadedByUserId { get; private set; }
}
