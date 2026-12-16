using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Domain.Scheduling;

namespace IIPL.Application.Leave;

// ------------------------------------------------------------------ configuration

public sealed record LeaveTypeDto(int Id, string Code, string Name, string? Description, string ColorHex, int DisplayOrder, bool IsActive, LeaveTypeRules Rules);

public sealed record LeaveTypeInput(int? Id, string Code, string Name, string? Description, string ColorHex, int DisplayOrder, LeaveTypeRules Rules);

public sealed record EntitlementDto(int LeaveTypeId, string LeaveTypeName, decimal AnnualDays, AccrualMethod AccrualMethod, decimal MaxCarryForwardDays);

public sealed record LeavePolicyDto(int Id, string Name, string? Description, bool IsDefault, bool IsActive, bool ProrateForNewJoiners,
    IReadOnlyList<EntitlementDto> Entitlements, int AssignedEmployees);

public sealed record EntitlementInput(int LeaveTypeId, decimal AnnualDays, AccrualMethod AccrualMethod, decimal MaxCarryForwardDays);

public sealed record LeavePolicyInput(int? Id, string Name, string? Description, bool ProrateForNewJoiners, IReadOnlyList<EntitlementInput> Entitlements);

public sealed record AssignPolicyInput(int EmployeeId, int PolicyId, DateOnly EffectiveFrom);

public sealed record LeaveSettingsDto(WeekDays OrganizationWeeklyOffDays, bool PendingReservesBalance, int MaxAttachmentSizeMb, string AllowedAttachmentExtensions,
    string ApplicationNumberPrefix, bool BirthdayGreetingsEnabled, int UpcomingLeaveReminderDays, byte[] RowVersion);

public sealed record LeaveSettingsInput(WeekDays OrganizationWeeklyOffDays, bool PendingReservesBalance, int MaxAttachmentSizeMb, string AllowedAttachmentExtensions,
    string ApplicationNumberPrefix, bool BirthdayGreetingsEnabled, int UpcomingLeaveReminderDays, byte[]? RowVersion = null);

// ------------------------------------------------------------------ holidays and working days

public sealed record HolidayScopeDto(int? BranchId, string? BranchName, int? DepartmentId, string? DepartmentName);

/// <summary>DayName and MonthName are derived from the date, never typed in.</summary>
public sealed record HolidayDto(int Id, DateOnly Date, string DayName, string MonthName, int Year, string Name, string? Description, HolidayCategory Category,
    bool IsOptional, IReadOnlyList<HolidayScopeDto> Scopes);

public sealed record HolidayScopeInput(int? BranchId, int? DepartmentId);

public sealed record HolidayInput(int? Id, DateOnly Date, string Name, string? Description, HolidayCategory Category, bool IsOptional,
    IReadOnlyList<HolidayScopeInput>? Scopes = null);

public sealed record YearWorkingDaysDto(int Year, WeekDays WeeklyOffDays, IReadOnlyList<MonthlyWorkingDays> Months)
{
    public int CalendarDays => Months.Sum(m => m.CalendarDays);
    public int WeeklyOffs => Months.Sum(m => m.WeeklyOffDays);
    public int Holidays => Months.Sum(m => m.Holidays);
    public int NonWorkingDays => Months.Sum(m => m.NonWorkingDays);
    public int WorkingDays => Months.Sum(m => m.WorkingDays);
}

// ------------------------------------------------------------------ balances

public sealed record LeaveBalanceDto(int LeaveTypeId, string LeaveTypeCode, string LeaveTypeName, string ColorHex, int Year,
    decimal Allocated, decimal CarriedForward, decimal Adjusted, decimal TotalAllocated, decimal Used, decimal Pending, decimal Remaining);

/// <summary>An employee's balances for one year. Unpaid days are counted from approved unpaid-type leave.</summary>
public sealed record LeaveBalanceSummaryDto(int EmployeeId, string EmployeeName, int Year, IReadOnlyList<LeaveBalanceDto> Balances, decimal UnpaidDaysTaken)
{
    public decimal TotalAllocated => Balances.Sum(b => b.TotalAllocated);
    public decimal TotalUsed => Balances.Sum(b => b.Used);
    public decimal TotalPending => Balances.Sum(b => b.Pending);
    public decimal TotalRemaining => Balances.Sum(b => b.Remaining);
}

public sealed record BalanceAdjustmentInput(int EmployeeId, int LeaveTypeId, int Year, decimal Days, bool IsCredit, string Remarks);

public sealed record BalanceTransactionDto(long Id, LeaveBalanceTransactionType Type, decimal Days, string? ApplicationNumber, string? Remarks,
    int? PerformedByUserId, DateTime OccurredAtUtc);

// ------------------------------------------------------------------ applications

public sealed record LeaveRequestInput(
    int LeaveTypeId,
    DateOnly StartDate,
    LeaveSession StartSession,
    DateOnly EndDate,
    LeaveSession EndSession,
    string Reason,
    string? EmergencyContact = null,
    string? AdditionalRemarks = null);

public sealed record LeavePreviewDto(
    int CalendarDays,
    decimal ChargeableDays,
    IReadOnlyList<LeaveDaySlot> Slots,
    bool TracksBalance,
    decimal? RemainingBefore,
    decimal? RemainingAfter,
    bool AttachmentRequired,
    LeaveRouteTier RouteTier);

public sealed record LeaveApplicantDto(int EmployeeId, string EmployeeCode, string Name, string Department, DateOnly DateOfJoining);

public sealed record LeaveSubmissionResult(int Id, string ApplicationNumber, LeaveStatus Status, LeaveRouteTier RouteTier, decimal ChargeableDays);

public sealed record LeaveApplicationListItem(
    int Id, string ApplicationNumber, int EmployeeId, string EmployeeCode, string EmployeeName, int DepartmentId, string Department,
    int LeaveTypeId, string LeaveTypeName, string ColorHex, DateOnly StartDate, LeaveSession StartSession, DateOnly EndDate, LeaveSession EndSession,
    int CalendarDays, decimal ChargeableDays, DateTime SubmittedAtUtc, LeaveStatus Status, LeaveRouteTier RouteTier, int AttachmentCount);

public sealed record LeaveApprovalActionDto(LeaveApprovalActionType Action, LeaveStatus? FromStatus, LeaveStatus ToStatus, string? ActorName, string? Remarks,
    DateTime OccurredAtUtc);

public sealed record LeaveDayDto(DateOnly Date, DayHalf Half, bool IsChargeable, NonChargeableReason NonChargeableReason);

public sealed record LeaveApplicationDetailDto(
    LeaveApplicationListItem Summary,
    string Reason,
    string? EmergencyContact,
    string? AdditionalRemarks,
    int? DecidedByUserId,
    DateTime? DecidedAtUtc,
    string? DecisionRemarks,
    DateTime? CancelledAtUtc,
    string? CancellationReason,
    IReadOnlyList<LeaveDayDto> Days,
    IReadOnlyList<LeaveApprovalActionDto> History,
    bool CanDecide,
    bool CanCancel,
    byte[] RowVersion);

public sealed record LeaveApplicationFilter(
    string? Search = null,
    int? EmployeeId = null,
    int? DepartmentId = null,
    int? LeaveTypeId = null,
    LeaveStatus? Status = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool PendingForMeOnly = false,
    int Page = 1,
    int PageSize = 20);

/// <summary>Approve / reject / cancel / override. RowVersion (from the detail view) makes a stale or duplicate decision fail.</summary>
public sealed record LeaveDecisionInput(int ApplicationId, string? Remarks, byte[]? RowVersion = null);

public sealed record LeaveApprovalSummaryDto(int Total, int Pending, int Approved, int Rejected, int Cancelled, int OnLeaveToday, int UpcomingApproved, int PendingForMe);

// ------------------------------------------------------------------ birthdays and notifications

/// <summary>Birthday as shown to everyone: name and day/month only, never the year or full date of birth.</summary>
public sealed record BirthdayDto(int EmployeeId, string Name, string Department, int Month, int Day, DateOnly CelebrationDate, bool IsToday);

public sealed record BirthdayGreetingDto(int EmployeeId, string Name, string Message);

public sealed record NotificationDto(long Id, NotificationCategory Category, string Title, string Body, string? LinkUrl, DateTime CreatedAtUtc, bool IsRead);
