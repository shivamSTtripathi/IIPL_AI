using IIPL.API.Infrastructure;
using IIPL.Application.Attendance;
using IIPL.Application.Authorization;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.API.Controllers;

/// <summary>Attendance for the signed-in employee, and scoped access to others' records.</summary>
[ApiController]
[Route("api/v1/attendance")]
public sealed class AttendanceController(IAttendanceService attendance) : ControllerBase
{
    [HttpGet("today"), HasPermission(Permissions.Attendance.Mark)]
    [ProducesResponseType<TodayAttendanceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Today(CancellationToken ct) => this.ToActionResult(await attendance.GetTodayAsync(ct));

    /// <summary>Punch in. Send an Idempotency-Key header (or body field) so retries do not create duplicates.</summary>
    [HttpPost("check-in"), HasPermission(Permissions.Attendance.Mark), EnableRateLimiting("attendance")]
    [ProducesResponseType<AttendanceActionResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckIn(CheckInRequest request, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        this.ToActionResult(await attendance.CheckInAsync(request with { IdempotencyKey = request.IdempotencyKey ?? idempotencyKey }, ct));

    [HttpPost("check-out"), HasPermission(Permissions.Attendance.Mark), EnableRateLimiting("attendance")]
    [ProducesResponseType<AttendanceActionResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckOut(CheckOutRequest request, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct) =>
        this.ToActionResult(await attendance.CheckOutAsync(request with { IdempotencyKey = request.IdempotencyKey ?? idempotencyKey }, ct));

    /// <summary>Acknowledge the current location privacy notice (required before the first punch).</summary>
    [HttpPost("consent"), HasPermission(Permissions.Attendance.Mark)]
    public async Task<IActionResult> Consent(CancellationToken ct) => this.ToActionResult(await attendance.AcknowledgeLocationNoticeAsync(ct));

    [HttpGet("history"), HasPermission(Permissions.Attendance.Mark)]
    [ProducesResponseType<IReadOnlyList<AttendanceDayDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> History(DateOnly from, DateOnly to, CancellationToken ct) =>
        this.ToActionResult(await attendance.GetMyHistoryAsync(from, to, ct));

    [HttpGet("month"), HasPermission(Permissions.Attendance.Mark)]
    [ProducesResponseType<MonthSummaryDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Month(int year, int month, CancellationToken ct) => this.ToActionResult(await attendance.GetMyMonthAsync(year, month, ct));

    /// <summary>An employee's attendance within the caller's data scope. Viewing coordinates is audited.</summary>
    [HttpGet("employees/{employeeId:int}")]
    [ProducesResponseType<EmployeeAttendanceDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Employee(int employeeId, DateOnly from, DateOnly to, CancellationToken ct) =>
        this.ToActionResult(await attendance.GetEmployeeAttendanceAsync(employeeId, from, to, ct));
}
