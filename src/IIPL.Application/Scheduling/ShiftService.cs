using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Organization;
using IIPL.Domain.Scheduling;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Scheduling;

public sealed record ShiftDto(int Id, string Name, TimeOnly StartTime, TimeOnly EndTime, int GraceMinutes, int HalfDayThresholdMinutes, int BreakMinutes,
    WeekDays WeeklyOffDays, bool IsDefault, bool IsActive, int EmployeeCount);

public sealed record ShiftInput(int? Id, string Name, TimeOnly StartTime, TimeOnly EndTime, int GraceMinutes, int HalfDayThresholdMinutes, int BreakMinutes, WeekDays WeeklyOffDays);

public sealed record PolicyDto(int Id, string Name, bool AllowOfficeGps, bool AllowField, bool AllowRemote, OutsideGeofenceAction OutsideGeofenceAction,
    bool AllowCheckInOnOffDays, int MinMinutesBetweenCheckInAndOut, bool IsDefault, bool IsActive, int EmployeeCount);

public sealed record PolicyInput(int? Id, string Name, bool AllowOfficeGps, bool AllowField, bool AllowRemote, OutsideGeofenceAction OutsideGeofenceAction,
    bool AllowCheckInOnOffDays, int MinMinutesBetweenCheckInAndOut);

public sealed class ShiftInputValidator : AbstractValidator<ShiftInput>
{
    public ShiftInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime).WithMessage("End time must be after start time (overnight shifts are not supported yet).");
        RuleFor(x => x.GraceMinutes).InclusiveBetween(0, 120);
        RuleFor(x => x.BreakMinutes).GreaterThanOrEqualTo(0)
            .Must((x, b) => b < (x.EndTime - x.StartTime).TotalMinutes).WithMessage("Break must be shorter than the shift.");
        RuleFor(x => x.HalfDayThresholdMinutes).GreaterThan(0)
            .Must((x, h) => h <= (x.EndTime - x.StartTime).TotalMinutes).WithMessage("Half-day threshold cannot exceed the shift length.");
    }
}

public sealed class PolicyInputValidator : AbstractValidator<PolicyInput>
{
    public PolicyInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.OutsideGeofenceAction).IsInEnum();
        RuleFor(x => x.MinMinutesBetweenCheckInAndOut).InclusiveBetween(0, 120);
        RuleFor(x => x).Must(x => x.AllowOfficeGps || x.AllowField || x.AllowRemote).WithName("Methods").WithMessage("Allow at least one attendance method.");
    }
}

public interface IShiftService
{
    Task<IReadOnlyList<ShiftDto>> ListShiftsAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SaveShiftAsync(ShiftInput input, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PolicyDto>> ListPoliciesAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SavePolicyAsync(PolicyInput input, CancellationToken cancellationToken = default);
}

/// <summary>Shifts and attendance policies (SRS FR-084 – FR-087).</summary>
public sealed class ShiftService(IApplicationDbContext db, IAuditService audit, IValidator<ShiftInput> shiftValidator, IValidator<PolicyInput> policyValidator) : IShiftService
{
    public async Task<IReadOnlyList<ShiftDto>> ListShiftsAsync(CancellationToken cancellationToken = default) =>
        await db.Shifts.AsNoTracking().OrderByDescending(s => s.IsDefault).ThenBy(s => s.Name)
            .Select(s => new ShiftDto(s.Id, s.Name, s.StartTime, s.EndTime, s.GraceMinutes, s.HalfDayThresholdMinutes, s.BreakMinutes, s.WeeklyOffDays,
                s.IsDefault, s.IsActive, db.Employees.Count(e => e.ShiftId == s.Id && e.Status != EmploymentStatus.Exited)))
            .ToListAsync(cancellationToken);

    public async Task<Result<int>> SaveShiftAsync(ShiftInput input, CancellationToken cancellationToken = default)
    {
        if (await shiftValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        if (await db.Shifts.AnyAsync(s => s.Id != input.Id && s.Name == name, cancellationToken))
        {
            return Error.Conflict("Shift.Duplicate", "A shift with this name already exists.");
        }

        Shift shift;
        if (input.Id is { } id)
        {
            var existing = await db.Shifts.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (existing is null)
            {
                return CommonErrors.NotFound(nameof(Shift), id);
            }

            shift = existing;
            var old = new { shift.Name, shift.StartTime, shift.EndTime, shift.GraceMinutes, shift.HalfDayThresholdMinutes, shift.BreakMinutes, shift.WeeklyOffDays };
            shift.Update(name, input.StartTime, input.EndTime, input.GraceMinutes, input.HalfDayThresholdMinutes, input.BreakMinutes, input.WeeklyOffDays);
            audit.Add("Shift.Updated", nameof(Shift), id.ToString(CultureInfo.InvariantCulture), old, input);
        }
        else
        {
            shift = new Shift(name, input.StartTime, input.EndTime, input.GraceMinutes, input.HalfDayThresholdMinutes, input.BreakMinutes, input.WeeklyOffDays);
            db.Shifts.Add(shift);
            audit.Add("Shift.Created", nameof(Shift), null, newValues: input);
        }

        await db.SaveChangesAsync(cancellationToken);
        return shift.Id;
    }

    public async Task<IReadOnlyList<PolicyDto>> ListPoliciesAsync(CancellationToken cancellationToken = default) =>
        await db.AttendancePolicies.AsNoTracking().OrderByDescending(p => p.IsDefault).ThenBy(p => p.Name)
            .Select(p => new PolicyDto(p.Id, p.Name, p.AllowOfficeGps, p.AllowField, p.AllowRemote, p.OutsideGeofenceAction, p.AllowCheckInOnOffDays,
                p.MinMinutesBetweenCheckInAndOut, p.IsDefault, p.IsActive, db.Employees.Count(e => e.AttendancePolicyId == p.Id && e.Status != EmploymentStatus.Exited)))
            .ToListAsync(cancellationToken);

    public async Task<Result<int>> SavePolicyAsync(PolicyInput input, CancellationToken cancellationToken = default)
    {
        if (await policyValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        if (await db.AttendancePolicies.AnyAsync(p => p.Id != input.Id && p.Name == name, cancellationToken))
        {
            return Error.Conflict("Policy.Duplicate", "A policy with this name already exists.");
        }

        AttendancePolicy policy;
        if (input.Id is { } id)
        {
            var existing = await db.AttendancePolicies.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (existing is null)
            {
                return CommonErrors.NotFound(nameof(AttendancePolicy), id);
            }

            policy = existing;
            var old = new { policy.Name, policy.AllowOfficeGps, policy.AllowField, policy.AllowRemote, policy.OutsideGeofenceAction };
            policy.Update(name, input.AllowOfficeGps, input.AllowField, input.AllowRemote, input.OutsideGeofenceAction, input.AllowCheckInOnOffDays, input.MinMinutesBetweenCheckInAndOut);
            audit.Add("AttendancePolicy.Updated", nameof(AttendancePolicy), id.ToString(CultureInfo.InvariantCulture), old, input);
        }
        else
        {
            policy = new AttendancePolicy(name, input.AllowOfficeGps, input.AllowField, input.AllowRemote, input.OutsideGeofenceAction, input.AllowCheckInOnOffDays, input.MinMinutesBetweenCheckInAndOut);
            db.AttendancePolicies.Add(policy);
            audit.Add("AttendancePolicy.Created", nameof(AttendancePolicy), null, newValues: input);
        }

        await db.SaveChangesAsync(cancellationToken);
        return policy.Id;
    }
}
