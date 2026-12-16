using IIPL.Domain.Common;

namespace IIPL.Domain.Leave;

/// <summary>
/// Running totals of one employee's leave type in one leave year (calendar year). The ledger
/// (<see cref="LeaveBalanceTransaction"/>) is the source of truth: every change goes through <see cref="Record"/>, which updates
/// the totals and returns the ledger row to save with it.
/// </summary>
public sealed class LeaveBalance : Entity<int>
{
    private LeaveBalance() { }

    public LeaveBalance(int employeeId, int leaveTypeId, int year)
    {
        if (year is < 2000 or > 2100)
        {
            throw new DomainException("Leave year is out of range.");
        }

        EmployeeId = employeeId;
        LeaveTypeId = leaveTypeId;
        Year = year;
    }

    public int EmployeeId { get; private set; }
    public int LeaveTypeId { get; private set; }
    public int Year { get; private set; }
    public decimal Allocated { get; private set; }
    public decimal CarriedForward { get; private set; }

    /// <summary>Net manual adjustments (credits minus debits); may be negative.</summary>
    public decimal Adjusted { get; private set; }

    public decimal Used { get; private set; }

    /// <summary>Days held by pending applications (when pending applications reserve balance).</summary>
    public decimal Pending { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public decimal TotalCredited => Allocated + CarriedForward + Adjusted;

    public decimal Remaining => TotalCredited - Used - Pending;

    /// <summary>Applies one ledger entry to the totals and returns it. <paramref name="days"/> is always positive.</summary>
    public LeaveBalanceTransaction Record(LeaveBalanceTransactionType type, decimal days, int? leaveApplicationId, string? remarks,
        int? performedByUserId, DateTime occurredAtUtc)
    {
        LeaveDays.EnsurePositive(days, "Days");
        switch (type)
        {
            case LeaveBalanceTransactionType.Allocation:
                Allocated += days;
                break;
            case LeaveBalanceTransactionType.CarryForward:
                CarriedForward += days;
                break;
            case LeaveBalanceTransactionType.Reserve:
                Pending += days;
                break;
            case LeaveBalanceTransactionType.ReleaseReserve:
                if (Pending < days)
                {
                    throw new DomainException("Cannot release more pending days than are reserved.");
                }

                Pending -= days;
                break;
            case LeaveBalanceTransactionType.Deduct:
                Used += days;
                break;
            case LeaveBalanceTransactionType.Restore:
                if (Used < days)
                {
                    throw new DomainException("Cannot restore more days than were used.");
                }

                Used -= days;
                break;
            case LeaveBalanceTransactionType.ManualCredit:
            case LeaveBalanceTransactionType.ManualDebit:
                if (string.IsNullOrWhiteSpace(remarks))
                {
                    throw new DomainException("Remarks are required for a manual balance adjustment.");
                }

                Adjusted += type == LeaveBalanceTransactionType.ManualCredit ? days : -days;
                break;
            default:
                throw new DomainException("Unknown balance transaction type.");
        }

        return new LeaveBalanceTransaction(this, type, days, leaveApplicationId, remarks, performedByUserId, occurredAtUtc);
    }
}

/// <summary>Append-only ledger row. An application can have at most one row of each type (unique index), so it is never deducted twice.</summary>
public sealed class LeaveBalanceTransaction : Entity<long>
{
    private LeaveBalanceTransaction() { }

    internal LeaveBalanceTransaction(LeaveBalance balance, LeaveBalanceTransactionType type, decimal days, int? leaveApplicationId, string? remarks,
        int? performedByUserId, DateTime occurredAtUtc)
    {
        Balance = balance;
        LeaveBalanceId = balance.Id;
        EmployeeId = balance.EmployeeId;
        LeaveTypeId = balance.LeaveTypeId;
        Year = balance.Year;
        Type = type;
        Days = days;
        LeaveApplicationId = leaveApplicationId;
        Remarks = Guard.Optional(remarks, nameof(Remarks), 500);
        PerformedByUserId = performedByUserId;
        OccurredAtUtc = occurredAtUtc;
    }

    public int LeaveBalanceId { get; private set; }
    public LeaveBalance? Balance { get; private set; }
    public int EmployeeId { get; private set; }
    public int LeaveTypeId { get; private set; }
    public int Year { get; private set; }
    public LeaveBalanceTransactionType Type { get; private set; }
    public decimal Days { get; private set; }
    public int? LeaveApplicationId { get; private set; }
    public string? Remarks { get; private set; }
    public int? PerformedByUserId { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
}
