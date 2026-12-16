using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Domain.Leave;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>
/// HR and Super Admin leave approval: the queue, decisions, cancellations, overrides and leave recorded on an employee's behalf.
/// Who may see or decide what is enforced in the leave services (tiers, own applications, row versions); this controller only shows it.
/// </summary>
[Authorize]
public sealed class LeaveApprovalsController(
    ILeaveApprovalService approvals,
    ILeaveApplicationService applications,
    ILeaveBalanceService balances,
    ILeaveAttachmentService attachments,
    ILeaveConfigurationService configuration,
    ILeaveLookupService lookups,
    TimeProvider clock) : Controller
{
    private DateOnly Today => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    /// <summary>The approval queue ("waiting for me") or every visible application ("all").</summary>
    public async Task<IActionResult> Index(string? view, string? search, int? departmentId, int? leaveTypeId, LeaveStatus? status, DateOnly? from,
        DateOnly? to, int page = 1, CancellationToken ct = default)
    {
        var all = string.Equals(view, "all", StringComparison.OrdinalIgnoreCase);
        var filter = new LeaveApplicationFilter(search, null, departmentId, leaveTypeId, all ? status : LeaveStatus.Pending, from, to, !all, Math.Max(1, page), 20);
        var result = await approvals.SearchAsync(filter, ct);
        if (result.IsFailure)
        {
            return Denied(result.Error);
        }

        var summary = await approvals.GetSummaryAsync(ct);
        var options = await lookups.GetAsync(ct);
        var types = await configuration.ListTypesAsync(true, ct);
        return View(new LeaveApprovalsModel(
            result.Value,
            summary.IsSuccess ? summary.Value : null,
            all,
            filter,
            options.IsSuccess ? options.Value.Departments : [],
            types.IsSuccess ? types.Value : [],
            Today));
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await applications.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return Denied(result.Error);
        }

        var detail = result.Value;
        var files = await attachments.ListAsync(id, ct);
        var balance = await balances.GetSummaryAsync(detail.Summary.EmployeeId, detail.Summary.StartDate.Year, ct);
        ViewBag.Attachments = files.IsSuccess ? files.Value : null;
        ViewBag.Balance = balance.IsSuccess ? balance.Value : null;
        return View(detail);
    }

    [HttpPost]
    public Task<IActionResult> Approve(int id, string? remarks, string? rowVersion, CancellationToken ct) =>
        DecideAsync(id, approvals.ApproveAsync(Decision(id, remarks, rowVersion), ct), "Leave approved. The employee has been notified.");

    [HttpPost]
    public Task<IActionResult> Reject(int id, string? remarks, string? rowVersion, CancellationToken ct) =>
        DecideAsync(id, approvals.RejectAsync(Decision(id, remarks, rowVersion), ct), "Leave rejected. The employee has been notified and any held days were returned.");

    [HttpPost, HasPermission(Permissions.Leave.CancelApproved)]
    public Task<IActionResult> CancelApproved(int id, string? remarks, string? rowVersion, CancellationToken ct) =>
        DecideAsync(id, approvals.CancelApprovedAsync(Decision(id, remarks, rowVersion), ct), "Approved leave cancelled. The days were returned to the balance.");

    [HttpPost, HasPermission(Permissions.Leave.Override)]
    public Task<IActionResult> Override(int id, string? remarks, string? rowVersion, CancellationToken ct) =>
        DecideAsync(id, approvals.OverrideRejectedAsync(Decision(id, remarks, rowVersion), ct), "The rejection was overridden and the leave is now approved.");

    [HttpPost, HasPermission(Permissions.Leave.Override)]
    public Task<IActionResult> Reroute(int id, LeaveRouteTier tier, string? remarks, string? rowVersion, CancellationToken ct) =>
        DecideAsync(id, approvals.RerouteAsync(Decision(id, remarks, rowVersion), tier, ct), $"The application was sent to {LeaveFormat.Tier(tier)} for approval.");

    [HasPermission(Permissions.Leave.RecordOnBehalf)]
    public async Task<IActionResult> Record(int? employeeId, CancellationToken ct)
    {
        var options = await lookups.GetAsync(ct);
        if (options.IsFailure)
        {
            return Denied(options.Error);
        }

        var types = await configuration.ListTypesAsync(false, ct);
        var rules = await attachments.GetRulesAsync(ct);
        return View(new LeaveRecordModel(options.Value.Employees, types.IsSuccess ? types.Value : [], rules, employeeId, Today));
    }

    [HttpPost, HasPermission(Permissions.Leave.RecordOnBehalf), RequestSizeLimit(LeaveUploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Record(int employeeId, [FromForm] Controllers.Api.LeaveApplyForm form, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        var input = new LeaveRequestInput(form.LeaveTypeId, form.StartDate, form.StartSession, form.EndDate, form.EndSession, form.Reason ?? string.Empty,
            form.EmergencyContact, form.AdditionalRemarks);
        Result<LeaveSubmissionResult> result;
        if (form.Attachment is { Length: > 0 } file)
        {
            await using var stream = await LeaveUploadLimits.BufferAsync(file, ct);
            result = await applications.SubmitOnBehalfAsync(employeeId, input, new LeaveFileUpload(file.FileName, file.ContentType, file.Length, stream), ct);
        }
        else
        {
            result = await applications.SubmitOnBehalfAsync(employeeId, input, null, ct);
        }

        if (result.IsFailure)
        {
            TempData["Error"] = result.Error.Message;
            return RedirectToAction(nameof(Record), new { employeeId });
        }

        TempData["Success"] = $"Leave {result.Value.ApplicationNumber} recorded ({result.Value.ChargeableDays:0.#} day(s)) and sent to {LeaveFormat.Tier(result.Value.RouteTier)} for approval.";
        return RedirectToAction(nameof(Details), new { id = result.Value.Id });
    }

    private static LeaveDecisionInput Decision(int id, string? remarks, string? rowVersion) =>
        new(id, string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(), LeaveFormat.DecodeRowVersion(rowVersion));

    private async Task<IActionResult> DecideAsync(int id, Task<Result> action, string success)
    {
        var result = await action;
        if (result.IsSuccess)
        {
            TempData["Success"] = success;
        }
        else
        {
            TempData["Error"] = result.Error.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private IActionResult Denied(Error error) => error.ToStatusCode() switch
    {
        StatusCodes.Status403Forbidden => Forbid(),
        StatusCodes.Status404NotFound => NotFound(),
        _ => BadRequest(error.Message),
    };
}
