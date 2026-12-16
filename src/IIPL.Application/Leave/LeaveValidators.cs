using FluentValidation;
using IIPL.Domain.Leave;

namespace IIPL.Application.Leave;

public sealed class LeaveRequestInputValidator : AbstractValidator<LeaveRequestInput>
{
    public LeaveRequestInputValidator()
    {
        RuleFor(x => x.LeaveTypeId).GreaterThan(0).WithMessage("Select a leave type.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).WithMessage("The end date must be on or after the start date.");
        RuleFor(x => x.StartSession).IsInEnum();
        RuleFor(x => x.EndSession).IsInEnum();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Enter the reason for leave.").MaximumLength(LeaveApplication.ReasonMaxLength);
        RuleFor(x => x.EmergencyContact).MaximumLength(150);
        RuleFor(x => x.AdditionalRemarks).MaximumLength(LeaveApplication.RemarksMaxLength);
    }
}

public sealed class LeaveTypeInputValidator : AbstractValidator<LeaveTypeInput>
{
    public LeaveTypeInputValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9_-]+$").WithMessage("Code may contain letters, digits, '-' and '_' only.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.ColorHex).NotEmpty().Matches("^#[0-9a-fA-F]{6}$").WithMessage("Colour must be a hex value such as #3b82f6.");
        RuleFor(x => x.DisplayOrder).InclusiveBetween(0, 1000);
        RuleFor(x => x.Rules).NotNull();
        RuleFor(x => x.Rules.MaxBackdatedDays).InclusiveBetween(0, 365).When(x => x.Rules is not null);
        RuleFor(x => x.Rules.MinNoticeDays).InclusiveBetween(0, 365).When(x => x.Rules is not null);
        RuleFor(x => x.Rules.MaxConsecutiveDays).InclusiveBetween(1, 366).When(x => x.Rules?.MaxConsecutiveDays is not null);
        RuleFor(x => x.Rules.AttachmentRequiredAfterDays).InclusiveBetween(0, 366).When(x => x.Rules?.AttachmentRequiredAfterDays is not null);
        RuleFor(x => x.Rules).Must(r => r.TracksBalance || !r.IsPaid).When(x => x.Rules is not null)
            .WithMessage("A paid leave type must track a balance.");
    }
}

public sealed class LeavePolicyInputValidator : AbstractValidator<LeavePolicyInput>
{
    public LeavePolicyInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Entitlements).NotNull();
        RuleFor(x => x.Entitlements).Must(e => e.Select(x => x.LeaveTypeId).Distinct().Count() == e.Count).When(x => x.Entitlements is not null)
            .WithMessage("Each leave type can appear only once in a policy.");
        RuleForEach(x => x.Entitlements).ChildRules(e =>
        {
            e.RuleFor(x => x.LeaveTypeId).GreaterThan(0);
            e.RuleFor(x => x.AnnualDays).InclusiveBetween(0m, LeavePolicyEntitlement.MaxDays).Must(LeaveDays.IsHalfStep)
                .WithMessage("Days must be whole or half days.");
            e.RuleFor(x => x.MaxCarryForwardDays).InclusiveBetween(0m, LeavePolicyEntitlement.MaxDays).Must(LeaveDays.IsHalfStep)
                .WithMessage("Days must be whole or half days.");
            e.RuleFor(x => x.AccrualMethod).IsInEnum();
        });
    }
}

public sealed class HolidayInputValidator : AbstractValidator<HolidayInput>
{
    public HolidayInputValidator()
    {
        RuleFor(x => x.Date).InclusiveBetween(new DateOnly(2000, 1, 1), new DateOnly(2100, 12, 31));
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Category).IsInEnum();
        RuleForEach(x => x.Scopes).Must(s => s.BranchId is not null || s.DepartmentId is not null)
            .WithMessage("Each scope needs a branch or a department.");
    }
}

public sealed class BalanceAdjustmentInputValidator : AbstractValidator<BalanceAdjustmentInput>
{
    public BalanceAdjustmentInputValidator()
    {
        RuleFor(x => x.EmployeeId).GreaterThan(0);
        RuleFor(x => x.LeaveTypeId).GreaterThan(0);
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
        RuleFor(x => x.Days).GreaterThan(0m).LessThanOrEqualTo(LeavePolicyEntitlement.MaxDays).Must(LeaveDays.IsHalfStep)
            .WithMessage("Days must be whole or half days.");
        RuleFor(x => x.Remarks).NotEmpty().WithMessage("Remarks are required for every manual adjustment.").MaximumLength(500);
    }
}

public sealed class LeaveSettingsInputValidator : AbstractValidator<LeaveSettingsInput>
{
    public LeaveSettingsInputValidator()
    {
        RuleFor(x => x.MaxAttachmentSizeMb).InclusiveBetween(1, LeaveSettings.MaxAttachmentSizeLimitMb);
        RuleFor(x => x.AllowedAttachmentExtensions).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ApplicationNumberPrefix).NotEmpty().MaximumLength(8).Matches("^[A-Za-z0-9]+$");
        RuleFor(x => x.UpcomingLeaveReminderDays).InclusiveBetween(0, 30);
    }
}
