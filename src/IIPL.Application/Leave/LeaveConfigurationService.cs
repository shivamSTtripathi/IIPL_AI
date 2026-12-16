using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Common;
using IIPL.Domain.Leave;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

public interface ILeaveConfigurationService
{
    /// <summary>Leave types. Anyone who can apply sees the active ones; Leave.ManageTypes also sees inactive ones.</summary>
    Task<Result<IReadOnlyList<LeaveTypeDto>>> ListTypesAsync(bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<Result<int>> SaveTypeAsync(LeaveTypeInput input, CancellationToken cancellationToken = default);
    Task<Result> SetTypeActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<LeavePolicyDto>>> ListPoliciesAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SavePolicyAsync(LeavePolicyInput input, CancellationToken cancellationToken = default);
    Task<Result> SetDefaultPolicyAsync(int id, CancellationToken cancellationToken = default);
    Task<Result> AssignPolicyAsync(AssignPolicyInput input, CancellationToken cancellationToken = default);

    Task<Result<LeaveSettingsDto>> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<Result> SaveSettingsAsync(LeaveSettingsInput input, CancellationToken cancellationToken = default);
}

/// <summary>Leave types, policies, entitlements and module settings. Nothing is hard-coded; changes need Leave.ManageTypes and are audited.</summary>
public sealed class LeaveConfigurationService(
    IApplicationDbContext db,
    LeaveAccess access,
    IAuditService audit,
    IValidator<LeaveTypeInput> typeValidator,
    IValidator<LeavePolicyInput> policyValidator,
    IValidator<LeaveSettingsInput> settingsValidator) : ILeaveConfigurationService
{
    public async Task<Result<IReadOnlyList<LeaveTypeDto>>> ListTypesAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var perms = await access.PermissionsAsync(cancellationToken);
        if (!perms.Contains(P.Leave.Apply) && !perms.Contains(P.Leave.ViewAll) && !perms.Contains(P.Leave.ManageTypes) && !perms.Contains(P.Leave.RecordOnBehalf))
        {
            return LeaveErrors.Forbidden;
        }

        var all = includeInactive && perms.Contains(P.Leave.ManageTypes);
        var types = await db.LeaveTypes.AsNoTracking().Where(t => all || t.IsActive).OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync(cancellationToken);
        return types.Select(ToDto).ToList();
    }

    public async Task<Result<int>> SaveTypeAsync(LeaveTypeInput input, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (await typeValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var code = input.Code.Trim().ToUpperInvariant();
        var name = input.Name.Trim();
        if (await db.LeaveTypes.AnyAsync(t => t.Id != input.Id && (t.Code == code || t.Name == name), cancellationToken))
        {
            return LeaveErrors.DuplicateType;
        }

        try
        {
            LeaveType type;
            if (input.Id is { } id)
            {
                var existing = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
                if (existing is null)
                {
                    return CommonErrors.NotFound(nameof(LeaveType), id);
                }

                type = existing;
                var old = new { type.Code, type.Name, type.ColorHex, type.DisplayOrder, type.Rules };
                type.Update(code, name, input.Description, input.ColorHex, input.DisplayOrder, input.Rules);
                audit.Add("LeaveType.Updated", nameof(LeaveType), Id(id), old, input);
            }
            else
            {
                type = new LeaveType(code, name, input.Description, input.ColorHex, input.DisplayOrder, input.Rules);
                db.LeaveTypes.Add(type);
                audit.Add("LeaveType.Created", nameof(LeaveType), null, newValues: input);
            }

            await db.SaveChangesAsync(cancellationToken);
            return type.Id;
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }
    }

    public async Task<Result> SetTypeActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var type = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (type is null)
        {
            return CommonErrors.NotFound(nameof(LeaveType), id);
        }

        type.SetActive(isActive);
        audit.Add(isActive ? "LeaveType.Activated" : "LeaveType.Deactivated", nameof(LeaveType), Id(id));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<LeavePolicyDto>>> ListPoliciesAsync(CancellationToken cancellationToken = default)
    {
        var perms = await access.PermissionsAsync(cancellationToken);
        if (!perms.Contains(P.Leave.ManageTypes) && !perms.Contains(P.Leave.ManageBalances))
        {
            return LeaveErrors.Forbidden;
        }

        var today = access.Today;
        var policies = await db.LeavePolicies.AsNoTracking().OrderByDescending(p => p.IsDefault).ThenBy(p => p.Name).ToListAsync(cancellationToken);
        var entitlements = await (from e in db.LeavePolicyEntitlements.AsNoTracking()
                                  join t in db.LeaveTypes.AsNoTracking() on e.LeaveTypeId equals t.Id
                                  orderby t.DisplayOrder, t.Name
                                  select new { e.LeavePolicyId, Dto = new EntitlementDto(t.Id, t.Name, e.AnnualDays, e.AccrualMethod, e.MaxCarryForwardDays) })
            .ToListAsync(cancellationToken);
        var assigned = await db.EmployeeLeavePolicies.AsNoTracking()
            .Where(a => a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today))
            .GroupBy(a => a.LeavePolicyId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        return policies.Select(p => new LeavePolicyDto(p.Id, p.Name, p.Description, p.IsDefault, p.IsActive, p.ProrateForNewJoiners,
            [.. entitlements.Where(e => e.LeavePolicyId == p.Id).Select(e => e.Dto)], assigned.GetValueOrDefault(p.Id))).ToList();
    }

    public async Task<Result<int>> SavePolicyAsync(LeavePolicyInput input, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (await policyValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        if (await db.LeavePolicies.AnyAsync(p => p.Id != input.Id && p.Name == name, cancellationToken))
        {
            return LeaveErrors.DuplicatePolicy;
        }

        var typeIds = input.Entitlements.Select(e => e.LeaveTypeId).ToList();
        var balanceTypes = await db.LeaveTypes.Where(t => typeIds.Contains(t.Id)).Select(t => new { t.Id, t.TracksBalance }).ToListAsync(cancellationToken);
        if (balanceTypes.Count != typeIds.Count)
        {
            return LeaveErrors.Rule("One of the leave types does not exist.");
        }

        if (balanceTypes.Any(t => !t.TracksBalance))
        {
            return LeaveErrors.Rule("Entitlements can only be set for leave types that track a balance.");
        }

        try
        {
            return await db.ExecuteInTransactionAsync<Result<int>>(async ct =>
            {
                LeavePolicy policy;
                if (input.Id is { } id)
                {
                    var existing = await db.LeavePolicies.FirstOrDefaultAsync(p => p.Id == id, ct);
                    if (existing is null)
                    {
                        return CommonErrors.NotFound(nameof(LeavePolicy), id);
                    }

                    policy = existing;
                    policy.Update(name, input.Description, input.ProrateForNewJoiners);
                }
                else
                {
                    policy = new LeavePolicy(name, input.Description, input.ProrateForNewJoiners);
                    if (!await db.LeavePolicies.AnyAsync(ct))
                    {
                        policy.MarkDefault(true);
                    }

                    db.LeavePolicies.Add(policy);
                    await db.SaveChangesAsync(ct);
                }

                var current = await db.LeavePolicyEntitlements.Where(e => e.LeavePolicyId == policy.Id).ToListAsync(ct);
                foreach (var e in input.Entitlements)
                {
                    var row = current.FirstOrDefault(c => c.LeaveTypeId == e.LeaveTypeId);
                    if (row is null)
                    {
                        db.LeavePolicyEntitlements.Add(new LeavePolicyEntitlement(policy.Id, e.LeaveTypeId, e.AnnualDays, e.AccrualMethod, e.MaxCarryForwardDays));
                    }
                    else
                    {
                        row.Update(e.AnnualDays, e.AccrualMethod, e.MaxCarryForwardDays);
                    }
                }

                foreach (var removed in current.Where(c => !typeIds.Contains(c.LeaveTypeId)))
                {
                    db.LeavePolicyEntitlements.Remove(removed);
                }

                audit.Add(input.Id is null ? "LeavePolicy.Created" : "LeavePolicy.Updated", nameof(LeavePolicy), Id(policy.Id), newValues: input);
                await db.SaveChangesAsync(ct);
                return policy.Id;
            }, cancellationToken);
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }
    }

    public async Task<Result> SetDefaultPolicyAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var policies = await db.LeavePolicies.ToListAsync(cancellationToken);
        var target = policies.FirstOrDefault(p => p.Id == id);
        if (target is null)
        {
            return CommonErrors.NotFound(nameof(LeavePolicy), id);
        }

        if (!target.IsActive)
        {
            return LeaveErrors.Rule("Activate the policy before making it the default.");
        }

        return await db.ExecuteInTransactionAsync<Result>(async ct =>
        {
            // Two saves, so the single-default unique index is never violated in between.
            foreach (var p in policies.Where(p => p.IsDefault && p.Id != id))
            {
                p.MarkDefault(false);
            }

            await db.SaveChangesAsync(ct);
            target.MarkDefault(true);
            audit.Add("LeavePolicy.DefaultChanged", nameof(LeavePolicy), Id(id));
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }, cancellationToken);
    }

    public async Task<Result> AssignPolicyAsync(AssignPolicyInput input, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (!await db.Employees.AnyAsync(e => e.Id == input.EmployeeId, cancellationToken))
        {
            return CommonErrors.NotFound("Employee", input.EmployeeId);
        }

        if (!await db.LeavePolicies.AnyAsync(p => p.Id == input.PolicyId && p.IsActive, cancellationToken))
        {
            return CommonErrors.NotFound(nameof(LeavePolicy), input.PolicyId);
        }

        try
        {
            // The open assignment ends the day before; later ones would overlap and are refused.
            var assignments = await db.EmployeeLeavePolicies.Where(a => a.EmployeeId == input.EmployeeId).ToListAsync(cancellationToken);
            if (assignments.Any(a => a.EffectiveFrom >= input.EffectiveFrom))
            {
                return LeaveErrors.Rule("The employee already has a policy assignment starting on or after this date.");
            }

            foreach (var open in assignments.Where(a => a.EffectiveTo is null || a.EffectiveTo >= input.EffectiveFrom))
            {
                open.EndOn(input.EffectiveFrom.AddDays(-1));
            }

            db.EmployeeLeavePolicies.Add(new EmployeeLeavePolicy(input.EmployeeId, input.PolicyId, input.EffectiveFrom, null));
            audit.Add("LeavePolicy.Assigned", "Employee", Id(input.EmployeeId), newValues: input);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }
    }

    public async Task<Result<LeaveSettingsDto>> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var s = await access.SettingsAsync(cancellationToken);
        return new LeaveSettingsDto(s.OrganizationWeeklyOffDays, s.PendingReservesBalance, s.MaxAttachmentSizeMb, s.AllowedAttachmentExtensions,
            s.ApplicationNumberPrefix, s.BirthdayGreetingsEnabled, s.UpcomingLeaveReminderDays, s.RowVersion);
    }

    public async Task<Result> SaveSettingsAsync(LeaveSettingsInput input, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageTypes, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (await settingsValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        try
        {
            var settings = await db.LeaveSettings.FirstOrDefaultAsync(cancellationToken);
            if (settings is null)
            {
                settings = LeaveSettings.CreateDefault();
                db.LeaveSettings.Add(settings);
            }
            else if (input.RowVersion is { Length: > 0 } && db is DbContext ctx)
            {
                ctx.Entry(settings).Property(x => x.RowVersion).OriginalValue = input.RowVersion;
            }

            var old = new { settings.OrganizationWeeklyOffDays, settings.PendingReservesBalance, settings.MaxAttachmentSizeMb, settings.AllowedAttachmentExtensions };
            settings.Update(input.OrganizationWeeklyOffDays, input.PendingReservesBalance, input.MaxAttachmentSizeMb, input.AllowedAttachmentExtensions,
                input.ApplicationNumberPrefix, input.BirthdayGreetingsEnabled, input.UpcomingLeaveReminderDays);
            audit.Add("LeaveSettings.Updated", nameof(LeaveSettings), "1", old, input with { RowVersion = null });
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    internal static LeaveTypeDto ToDto(LeaveType t) => new(t.Id, t.Code, t.Name, t.Description, t.ColorHex, t.DisplayOrder, t.IsActive, t.Rules);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}
