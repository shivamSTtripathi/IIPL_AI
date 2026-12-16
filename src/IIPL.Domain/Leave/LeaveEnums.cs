namespace IIPL.Domain.Leave;

public enum LeaveStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}

/// <summary>
/// Approval tier, fixed when the application is submitted. Standard applications (ordinary employees) are decided by holders of
/// Leave.ApproveStandard (HR); Escalated applications (applicants who are themselves approvers, e.g. HR) by Leave.ApproveEscalated (Super Admin).
/// </summary>
public enum LeaveRouteTier
{
    Standard = 1,
    Escalated = 2,
}

/// <summary>Part of a day requested. A multi-day leave may start in the second half and end in the first half.</summary>
public enum LeaveSession
{
    FullDay = 0,
    FirstHalf = 1,
    SecondHalf = 2,
}

public enum DayHalf
{
    FirstHalf = 1,
    SecondHalf = 2,
}

public enum NonChargeableReason
{
    None = 0,
    WeeklyOff = 1,
    Holiday = 2,
}

/// <summary>Kinds of ledger entries. Each changes exactly one bucket of a <see cref="LeaveBalance"/> by a positive number of days.</summary>
public enum LeaveBalanceTransactionType
{
    /// <summary>Allocated += days (yearly entitlement, top-up for monthly accrual).</summary>
    Allocation = 1,

    /// <summary>CarriedForward += days (unused days brought from the previous year).</summary>
    CarryForward = 2,

    /// <summary>Pending += days (submitted application holds balance).</summary>
    Reserve = 3,

    /// <summary>Pending -= days (application decided or cancelled).</summary>
    ReleaseReserve = 4,

    /// <summary>Used += days (application approved).</summary>
    Deduct = 5,

    /// <summary>Used -= days (approved leave cancelled).</summary>
    Restore = 6,

    /// <summary>Adjusted += days (manual credit by HR, remarks mandatory).</summary>
    ManualCredit = 7,

    /// <summary>Adjusted -= days (manual debit by HR, remarks mandatory).</summary>
    ManualDebit = 8,
}

public enum LeaveApprovalActionType
{
    Submitted = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
    Overridden = 5,
    Rerouted = 6,
    AttachmentAdded = 7,
}

public enum AccrualMethod
{
    /// <summary>The full annual entitlement is available from the start of the year (prorated for joiners if the policy says so).</summary>
    Upfront = 1,

    /// <summary>One twelfth of the annual entitlement becomes available each month.</summary>
    Monthly = 2,
}

public enum HolidayCategory
{
    National = 1,
    Festival = 2,
    Religious = 3,
    Company = 4,
    Regional = 5,
}
