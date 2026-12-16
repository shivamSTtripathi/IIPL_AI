using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Domain.Leave;
using IIPL.Domain.Scheduling;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Leave settings for HR and Super Admin: leave types, policies and entitlements, general rules, and employee balances.</summary>
[Authorize]
public sealed class LeaveSettingsController(
    ILeaveConfigurationService configuration,
    ILeaveBalanceService balances,
    ILeaveLookupService lookups,
    TimeProvider clock) : Controller
{
    private int ThisYear => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime).Year;

    [HasPermission(Permissions.Leave.ManageTypes)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var types = await configuration.ListTypesAsync(true, ct);
        var policies = await configuration.ListPoliciesAsync(ct);
        var settings = await configuration.GetSettingsAsync(ct);
        if (types.IsFailure || policies.IsFailure || settings.IsFailure)
        {
            return Forbid();
        }

        return View(new LeaveSettingsModel(types.Value, policies.Value, settings.Value, ThisYear));
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageTypes)]
    public async Task<IActionResult> SaveType(LeaveTypeForm form, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        var rules = new LeaveTypeRules
        {
            IsPaid = form.IsPaid,
            TracksBalance = form.TracksBalance,
            AllowHalfDay = form.AllowHalfDay,
            ExcludeWeeklyOffs = form.ExcludeWeeklyOffs,
            ExcludeHolidays = form.ExcludeHolidays,
            RequiresAttachment = form.RequiresAttachment,
            AttachmentRequiredAfterDays = form.AttachmentRequiredAfterDays,
            MaxBackdatedDays = form.MaxBackdatedDays,
            MinNoticeDays = form.MinNoticeDays,
            MaxConsecutiveDays = form.MaxConsecutiveDays,
            AllowNegativeBalance = form.AllowNegativeBalance,
        };
        var result = await configuration.SaveTypeAsync(
            new LeaveTypeInput(form.Id, form.Code ?? string.Empty, form.Name ?? string.Empty, form.Description, form.ColorHex ?? "#64748b", form.DisplayOrder, rules), ct);
        Flash(result.IsSuccess, $"Leave type \"{form.Name}\" saved.", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Index), null, "types");
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageTypes)]
    public async Task<IActionResult> SetTypeActive(int id, bool isActive, CancellationToken ct)
    {
        var result = await configuration.SetTypeActiveAsync(id, isActive, ct);
        Flash(result.IsSuccess, isActive ? "Leave type turned on." : "Leave type turned off. Existing applications are kept.", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Index), null, "types");
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageTypes)]
    public async Task<IActionResult> SavePolicy(int? id, string? name, string? description, bool prorateForNewJoiners, List<EntitlementForm>? entitlements,
        CancellationToken ct)
    {
        var rows = (entitlements ?? []).Where(e => e.Include)
            .Select(e => new EntitlementInput(e.LeaveTypeId, e.AnnualDays, e.AccrualMethod, e.MaxCarryForwardDays)).ToList();
        var result = await configuration.SavePolicyAsync(new LeavePolicyInput(id, name ?? string.Empty, description, prorateForNewJoiners, rows), ct);
        Flash(result.IsSuccess, $"Policy \"{name}\" saved. Use \"Allocate balances\" to apply new entitlements to this year.", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Index), null, "policies");
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageTypes)]
    public async Task<IActionResult> SetDefaultPolicy(int id, CancellationToken ct)
    {
        var result = await configuration.SetDefaultPolicyAsync(id, ct);
        Flash(result.IsSuccess, "Default policy changed. It applies to employees without a policy of their own.", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Index), null, "policies");
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageTypes)]
    public async Task<IActionResult> SaveSettings(List<DayOfWeek>? weeklyOff, bool pendingReservesBalance, int maxAttachmentSizeMb, string? allowedAttachmentExtensions,
        string? applicationNumberPrefix, bool birthdayGreetingsEnabled, int upcomingLeaveReminderDays, string? rowVersion, CancellationToken ct)
    {
        var days = WeekDays.None;
        foreach (var d in weeklyOff ?? [])
        {
            days |= d.ToFlag();
        }

        var result = await configuration.SaveSettingsAsync(new LeaveSettingsInput(days, pendingReservesBalance, maxAttachmentSizeMb,
            allowedAttachmentExtensions ?? string.Empty, applicationNumberPrefix ?? string.Empty, birthdayGreetingsEnabled, upcomingLeaveReminderDays,
            LeaveFormat.DecodeRowVersion(rowVersion)), ct);
        Flash(result.IsSuccess, "Leave settings saved.", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Index), null, "general");
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageBalances)]
    public async Task<IActionResult> Allocate(int year, CancellationToken ct)
    {
        var result = await balances.AllocateYearAsync(year, ct);
        Flash(result.IsSuccess, result.IsSuccess ? $"{result.Value} balance(s) created or topped up for {year} from the employees' policies." : string.Empty,
            result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Balances), new { year });
    }

    /// <summary>One employee's balances and ledger, with manual adjustment and policy assignment.</summary>
    [HasPermission(Permissions.Leave.ManageBalances)]
    public async Task<IActionResult> Balances(int? employeeId, int? year, int? leaveTypeId, CancellationToken ct)
    {
        var y = year ?? ThisYear;
        var options = await lookups.GetAsync(ct);
        if (options.IsFailure)
        {
            return Forbid();
        }

        LeaveBalanceSummaryDto? summary = null;
        IReadOnlyList<BalanceTransactionDto> ledger = [];
        if (employeeId is { } id)
        {
            var s = await balances.GetSummaryAsync(id, y, ct);
            if (s.IsFailure)
            {
                TempData["Error"] = s.Error.Message;
            }
            else
            {
                summary = s.Value;
                var typeId = leaveTypeId ?? (summary.Balances.Count > 0 ? summary.Balances[0].LeaveTypeId : (int?)null);
                if (typeId is { } t)
                {
                    var l = await balances.ListTransactionsAsync(id, t, y, ct);
                    ledger = l.IsSuccess ? l.Value : [];
                    leaveTypeId = t;
                }
            }
        }

        var policies = await configuration.ListPoliciesAsync(ct);
        return View(new LeaveBalancesModel(options.Value.Employees, employeeId, y, leaveTypeId, summary, ledger,
            policies.IsSuccess ? policies.Value : [], IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime)));
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageBalances)]
    public async Task<IActionResult> Adjust(int employeeId, int leaveTypeId, int year, decimal days, bool isCredit, string? remarks, CancellationToken ct)
    {
        var result = await balances.AdjustAsync(new BalanceAdjustmentInput(employeeId, leaveTypeId, year, days, isCredit, remarks ?? string.Empty), ct);
        Flash(result.IsSuccess, $"Balance {(isCredit ? "credited" : "debited")} by {days:0.#} day(s).", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Balances), new { employeeId, year, leaveTypeId });
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageBalances)]
    public async Task<IActionResult> AssignPolicy(int employeeId, int policyId, DateOnly effectiveFrom, int year, CancellationToken ct)
    {
        var result = await configuration.AssignPolicyAsync(new AssignPolicyInput(employeeId, policyId, effectiveFrom), ct);
        Flash(result.IsSuccess, "Policy assigned. Allocate balances to apply its entitlements.", result.IsFailure ? result.Error.Message : null);
        return RedirectToAction(nameof(Balances), new { employeeId, year });
    }

    private void Flash(bool ok, string success, string? error) => TempData[ok ? "Success" : "Error"] = ok ? success : error;
}

/// <summary>Form fields of a leave type (rules are flattened for simple HTML binding).</summary>
public sealed class LeaveTypeForm
{
    public int? Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? ColorHex { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsPaid { get; set; }
    public bool TracksBalance { get; set; }
    public bool AllowHalfDay { get; set; }
    public bool ExcludeWeeklyOffs { get; set; }
    public bool ExcludeHolidays { get; set; }
    public bool RequiresAttachment { get; set; }
    public int? AttachmentRequiredAfterDays { get; set; }
    public int MaxBackdatedDays { get; set; }
    public int MinNoticeDays { get; set; }
    public int? MaxConsecutiveDays { get; set; }
    public bool AllowNegativeBalance { get; set; }
}

public sealed class EntitlementForm
{
    public bool Include { get; set; }
    public int LeaveTypeId { get; set; }
    public decimal AnnualDays { get; set; }
    public AccrualMethod AccrualMethod { get; set; } = AccrualMethod.Upfront;
    public decimal MaxCarryForwardDays { get; set; }
}
