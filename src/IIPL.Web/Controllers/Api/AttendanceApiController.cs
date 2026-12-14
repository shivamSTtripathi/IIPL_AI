using IIPL.Application.Attendance;
using IIPL.Application.Authorization;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.Web.Controllers.Api;

/// <summary>JSON endpoints used by the employee dashboard (cookie auth + antiforgery header).</summary>
[ApiController]
[Route("web-api/attendance")]
[HasPermission(Permissions.Attendance.Mark)]
public sealed class AttendanceApiController(IAttendanceService attendance) : ControllerBase
{
    [HttpGet("today")]
    public async Task<IActionResult> Today(CancellationToken ct) => this.ToActionResult(await attendance.GetTodayAsync(ct));

    [HttpPost("check-in"), EnableRateLimiting("attendance")]
    public async Task<IActionResult> CheckIn([FromBody] CheckInRequest request, CancellationToken ct) =>
        this.ToActionResult(await attendance.CheckInAsync(request, ct));

    [HttpPost("check-out"), EnableRateLimiting("attendance")]
    public async Task<IActionResult> CheckOut([FromBody] CheckOutRequest request, CancellationToken ct) =>
        this.ToActionResult(await attendance.CheckOutAsync(request, ct));

    [HttpPost("consent")]
    public async Task<IActionResult> Consent(CancellationToken ct) => this.ToActionResult(await attendance.AcknowledgeLocationNoticeAsync(ct));

    [HttpGet("month")]
    public async Task<IActionResult> Month(int year, int month, CancellationToken ct) => this.ToActionResult(await attendance.GetMyMonthAsync(year, month, ct));

    [HttpGet("history")]
    public async Task<IActionResult> History(DateOnly from, DateOnly to, CancellationToken ct) =>
        this.ToActionResult(await attendance.GetMyHistoryAsync(from, to, ct));
}
