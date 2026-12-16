using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Domain.Leave;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Employee self-service for leave: dashboard, apply, history, details, cancel and documents. Approval screens come in Phase 4.</summary>
public sealed class LeaveController(
    ILeaveApplicationService applications,
    ILeaveBalanceService balances,
    ILeaveConfigurationService configuration,
    ILeaveAttachmentService attachments,
    IHolidayService holidays,
    IBirthdayService birthdays,
    ICurrentUser currentUser,
    TimeProvider clock) : Controller
{
    private DateOnly Today => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    [HasPermission(Permissions.Leave.Apply)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (currentUser.EmployeeId is null)
        {
            TempData["Error"] = "Your account is not linked to an employee profile, so leave is not available.";
            return RedirectToAction("Index", "Home");
        }

        var today = Today;
        var balance = await balances.GetSummaryAsync(null, today.Year, ct);
        if (balance.IsFailure)
        {
            TempData["Error"] = balance.Error.Message;
            return RedirectToAction("Index", "Home");
        }

        var recent = await applications.ListMineAsync(null, null, 1, 5, ct);
        var upcomingLeave = await applications.ListMineAsync(LeaveStatus.Approved, null, 1, 50, ct);
        var holidayList = await holidays.ListAsync(today.Year, ct);
        var nextYear = today.Month == 12 ? await holidays.ListAsync(today.Year + 1, ct) : null;
        var greetings = await birthdays.GetTodayGreetingsAsync(ct);

        var model = new LeaveDashboardModel(
            balance.Value,
            recent.IsSuccess ? recent.Value.Items : [],
            upcomingLeave.IsSuccess ? [.. upcomingLeave.Value.Items.Where(a => a.EndDate >= today).OrderBy(a => a.StartDate).Take(5)] : [],
            [.. (holidayList.IsSuccess ? holidayList.Value : []).Concat(nextYear is { IsSuccess: true } ? nextYear.Value : [])
                .Where(h => h.Date >= today).OrderBy(h => h.Date).Take(5)],
            greetings.IsSuccess ? greetings.Value : [],
            today);
        return View(model);
    }

    [HasPermission(Permissions.Leave.Apply)]
    public async Task<IActionResult> Apply(DateOnly? date, CancellationToken ct)
    {
        var applicant = await applications.GetApplicantAsync(ct);
        if (applicant.IsFailure)
        {
            TempData["Error"] = applicant.Error.Message;
            return RedirectToAction("Index", "Home");
        }

        var types = await configuration.ListTypesAsync(false, ct);
        var rules = await attachments.GetRulesAsync(ct);
        return View(new LeaveApplyModel(applicant.Value, types.IsSuccess ? types.Value : [], rules, date, Today));
    }

    [HasPermission(Permissions.Leave.Apply)]
    public async Task<IActionResult> History(LeaveStatus? status, int? year, int page = 1, CancellationToken ct = default)
    {
        var result = await applications.ListMineAsync(status, year, page, 20, ct);
        if (result.IsFailure)
        {
            TempData["Error"] = result.Error.Message;
            return RedirectToAction("Index", "Home");
        }

        ViewBag.Status = status;
        ViewBag.Year = year;
        ViewBag.Today = Today;
        return View(result.Value);
    }

    [HasPermission(Permissions.Leave.Apply)]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await applications.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.ToStatusCode() == StatusCodes.Status403Forbidden ? Forbid() : NotFound();
        }

        var files = await attachments.ListAsync(id, ct);
        ViewBag.Attachments = files.IsSuccess ? files.Value : null;
        ViewBag.AttachmentRules = await attachments.GetRulesAsync(ct);
        return View(result.Value);
    }

    [HttpPost, HasPermission(Permissions.Leave.Apply)]
    public async Task<IActionResult> Cancel(int id, string? remarks, string? rowVersion, CancellationToken ct)
    {
        var result = await applications.CancelOwnAsync(new LeaveDecisionInput(id, remarks, LeaveFormat.DecodeRowVersion(rowVersion)), ct);
        if (result.IsSuccess)
        {
            TempData["Success"] = "Your leave application was withdrawn. Any reserved days were returned to your balance.";
        }
        else
        {
            TempData["Error"] = result.Error.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, HasPermission(Permissions.Leave.Apply), RequestSizeLimit(LeaveUploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> AddAttachment(int id, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            TempData["Error"] = "Please choose a file to attach.";
            return RedirectToAction(nameof(Details), new { id });
        }

        await using var stream = await LeaveUploadLimits.BufferAsync(file, ct);
        var result = await attachments.AddAsync(id, new LeaveFileUpload(file.FileName, file.ContentType, file.Length, stream), ct);
        if (result.IsSuccess)
        {
            TempData["Success"] = "Document attached.";
        }
        else
        {
            TempData["Error"] = result.Error.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Streams a supporting document after the service has checked access. Never a public URL.</summary>
    [HttpGet]
    public async Task<IActionResult> Attachment(int id, bool download = false, CancellationToken ct = default)
    {
        var result = await attachments.OpenAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.ToStatusCode() == StatusCodes.Status403Forbidden ? Forbid() : NotFound();
        }

        var file = result.Value;
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return download || !file.CanPreview
            ? File(file.Content, file.ContentType, file.FileName)
            : File(file.Content, file.ContentType);
    }

    [HasPermission(Permissions.Leave.ViewCalendar)]
    public IActionResult Calendar() => View();

    /// <summary>Today's birthdays and the next twelve months. Only names and day/month are shown, never the year of birth.</summary>
    [HasPermission(Permissions.Leave.ViewCalendar)]
    public async Task<IActionResult> Birthdays(CancellationToken ct)
    {
        var today = Today;
        var list = await birthdays.ListAsync(today, today.AddDays(364), ct);
        var greetings = await birthdays.GetTodayGreetingsAsync(ct);
        return View(new BirthdaysModel(list.IsSuccess ? list.Value : [], greetings.IsSuccess ? greetings.Value : [], today));
    }
}

/// <summary>Upload limits for leave documents. The configurable per-file limit (Leave Settings, max 25 MB) is enforced in the service.</summary>
public static class LeaveUploadLimits
{
    public const long MaxRequestBytes = 26L * 1024 * 1024;

    /// <summary>Copies the upload into a seekable buffer so its real file signature can be checked before it is stored.</summary>
    public static async Task<MemoryStream> BufferAsync(IFormFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;
        return buffer;
    }
}
