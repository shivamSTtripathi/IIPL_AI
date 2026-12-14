using IIPL.API.Infrastructure;
using IIPL.Application.Authorization;
using IIPL.Application.Dashboard;
using IIPL.Domain.Attendance;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.API.Controllers;

/// <summary>Management dashboard data, limited to the caller's data scope.</summary>
[ApiController]
[Route("api/v1/dashboard")]
[HasPermission(Permissions.Dashboard.ViewManagement)]
public sealed class DashboardController(IDashboardService dashboard) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(DateOnly? date, int? departmentId, CancellationToken ct) => this.ToActionResult(await dashboard.GetSummaryAsync(date, departmentId, ct));

    [HttpGet("departments")]
    public async Task<IActionResult> Departments(DateOnly? date, CancellationToken ct) => this.ToActionResult(await dashboard.GetDepartmentStatsAsync(date, ct));

    [HttpGet("trend")]
    public async Task<IActionResult> Trend(int days = 30, int? departmentId = null, CancellationToken ct = default) => this.ToActionResult(await dashboard.GetTrendAsync(days, departmentId, ct));

    [HttpGet("live")]
    public async Task<IActionResult> Live(DateOnly? date, int? departmentId, string? status, AttendanceMethod? method, string? search, CancellationToken ct) =>
        this.ToActionResult(await dashboard.GetLiveActivityAsync(date, new LiveActivityFilter(departmentId, status, method, search), ct));
}
