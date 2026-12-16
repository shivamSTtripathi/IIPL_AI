using IIPL.Shared.Results;

namespace IIPL.Application.Leave;

public static class LeaveErrors
{
    public static readonly Error Forbidden = Error.Forbidden("Leave.Forbidden", "You do not have permission for this leave operation.");
    public static readonly Error NotVisible = Error.Forbidden("Leave.NotVisible", "You do not have access to this leave application.");
    public static readonly Error CannotDecideTier = Error.Forbidden("Leave.CannotDecideTier", "This application must be decided by a higher-level approver.");
    public static readonly Error SelfDecision = Error.Forbidden("Leave.SelfDecision", "You cannot decide your own leave application.");
    public static readonly Error NotOwnApplication = Error.Forbidden("Leave.NotOwnApplication", "You can only cancel your own leave applications.");
    public static readonly Error LeaveTypeInactive = Error.Validation("Leave.TypeInactive", "This leave type is not available.");
    public static readonly Error EmployeeInactive = Error.Validation("Leave.EmployeeInactive", "Leave cannot be applied for an employee who is suspended or has left.");
    public static readonly Error CrossesYear = Error.Validation("Leave.CrossesYear", "A leave cannot run across 31 December. Submit one application for each year.");
    public static readonly Error BeforeJoining = Error.Validation("Leave.BeforeJoining", "Leave cannot start before the date of joining.");
    public static readonly Error TooFarAhead = Error.Validation("Leave.TooFarAhead", "Leave can be applied for this year and next year only.");
    public static readonly Error HalfDayNotAllowed = Error.Validation("Leave.HalfDayNotAllowed", "This leave type does not allow half days.");
    public static readonly Error NoChargeableDays = Error.Validation("Leave.NoChargeableDays", "The selected dates are only weekly offs or holidays, so there is no leave to apply for.");
    public static readonly Error Overlap = Error.Conflict("Leave.Overlap", "You already have a pending or approved leave on one or more of these dates.");
    public static readonly Error AlreadyDecided = Error.Conflict("Leave.AlreadyDecided", "This application was already decided or changed by someone else. Reload and try again.");
    public static readonly Error RemarksRequired = Error.Validation("Leave.RemarksRequired", "Remarks are required for this action.");
    public static readonly Error BalanceExists = Error.Conflict("Leave.BalanceBusy", "The leave balance was changed at the same time. Please try again.");
    public static readonly Error DuplicateType = Error.Conflict("Leave.DuplicateType", "A leave type with this code or name already exists.");
    public static readonly Error DuplicatePolicy = Error.Conflict("Leave.DuplicatePolicy", "A leave policy with this name already exists.");
    public static readonly Error DuplicateHoliday = Error.Conflict("Leave.DuplicateHoliday", "This holiday already exists on that date.");
    public static readonly Error NoBalanceForType = Error.Validation("Leave.NoBalanceForType", "This leave type does not use a balance.");

    public static Error Backdated(int maxDays) => Error.Validation("Leave.Backdated",
        maxDays == 0 ? "This leave type cannot start in the past." : $"This leave type can start at most {maxDays} day(s) in the past.");

    public static Error Notice(int days) => Error.Validation("Leave.Notice", $"This leave type needs {days} day(s) of notice.");

    public static Error TooLong(int days) => Error.Validation("Leave.TooLong", $"This leave type allows at most {days} consecutive day(s).");

    public static Error InsufficientBalance(decimal remaining, decimal requested) => Error.Validation("Leave.InsufficientBalance",
        $"Not enough balance: {remaining:0.#} day(s) remaining, {requested:0.#} requested. Choose a smaller range or Unpaid Leave.");

    public static readonly Error AttachmentRequired = Error.Validation("Leave.AttachmentRequired", "This leave type needs a supporting document. Please attach one.");
    public static readonly Error AttachmentsNotVisible = Error.Forbidden("Leave.AttachmentsNotVisible", "You do not have access to this application's documents.");
    public static readonly Error CalendarForbidden = Error.Forbidden("Leave.CalendarForbidden", "You do not have access to the leave calendar.");

    public static Error InvalidAttachment(string message) => Error.Validation("Leave.InvalidAttachment", message);

    public static Error Rule(string message) => Error.Validation("Leave.Rule", message);
}
