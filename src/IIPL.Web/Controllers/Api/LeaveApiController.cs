using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Domain.Leave;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

/// <summary>JSON endpoints for the leave calendar and the apply page (cookie auth + antiforgery header).</summary>
[ApiController]
[Route("web-api/leave")]
public sealed class LeaveApiController(ILeaveCalendarService calendar, ILeaveApplicationService applications) : ControllerBase
{
    /// <summary>One month of the unified calendar. Access (own leave vs everyone's) is decided in the service.</summary>
    [HttpGet("calendar")]
    public async Task<IActionResult> Calendar(int year, int month, bool everyone = false, CancellationToken ct = default) =>
        this.ToActionResult(await calendar.GetMonthAsync(year, month, everyone, ct));

    /// <summary>Live day count, balance effect and approver for the selected dates. Saves nothing.</summary>
    [HttpPost("preview"), HasPermission(Permissions.Leave.Apply)]
    public async Task<IActionResult> Preview([FromBody] LeaveRequestInput input, CancellationToken ct) =>
        this.ToActionResult(await applications.PreviewAsync(input, null, ct));

    /// <summary>Live preview for HR recording leave on an employee's behalf.</summary>
    [HttpPost("preview-for/{employeeId:int}"), HasPermission(Permissions.Leave.RecordOnBehalf)]
    public async Task<IActionResult> PreviewFor(int employeeId, [FromBody] LeaveRequestInput input, CancellationToken ct) =>
        this.ToActionResult(await applications.PreviewAsync(input, employeeId, ct));

    /// <summary>Submits the application with an optional supporting document (multipart form).</summary>
    [HttpPost("apply"), HasPermission(Permissions.Leave.Apply), RequestSizeLimit(LeaveUploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Apply([FromForm] LeaveApplyForm form, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        var input = new LeaveRequestInput(form.LeaveTypeId, form.StartDate, form.StartSession, form.EndDate, form.EndSession, form.Reason ?? string.Empty,
            form.EmergencyContact, form.AdditionalRemarks);
        if (form.Attachment is not { Length: > 0 } file)
        {
            return this.ToActionResult(await applications.SubmitAsync(input, null, ct));
        }

        await using var stream = await LeaveUploadLimits.BufferAsync(file, ct);
        return this.ToActionResult(await applications.SubmitAsync(input, new LeaveFileUpload(file.FileName, file.ContentType, file.Length, stream), ct));
    }
}

public sealed class LeaveApplyForm
{
    public int LeaveTypeId { get; set; }
    public DateOnly StartDate { get; set; }
    public LeaveSession StartSession { get; set; } = LeaveSession.FullDay;
    public DateOnly EndDate { get; set; }
    public LeaveSession EndSession { get; set; } = LeaveSession.FullDay;
    public string? Reason { get; set; }
    public string? EmergencyContact { get; set; }
    public string? AdditionalRemarks { get; set; }
    public IFormFile? Attachment { get; set; }
}
