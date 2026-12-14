using IIPL.Application.Authorization;
using IIPL.Application.Dashboard;
using IIPL.Domain.Attendance;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

[ApiController]
[Route("web-api/dashboard")]
[HasPermission(Permissions.Dashboard.ViewManagement)]
public sealed class DashboardApiController(IDashboardService dashboard) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(DateOnly? date, int? departmentId, CancellationToken ct) =>
        this.ToActionResult(await dashboard.GetSummaryAsync(date, departmentId, ct));

    [HttpGet("departments")]
    public async Task<IActionResult> Departments(DateOnly? date, CancellationToken ct) =>
        this.ToActionResult(await dashboard.GetDepartmentStatsAsync(date, ct));

    [HttpGet("trend")]
    public async Task<IActionResult> Trend(int days = 30, int? departmentId = null, CancellationToken ct = default) =>
        this.ToActionResult(await dashboard.GetTrendAsync(days, departmentId, ct));

    [HttpGet("live")]
    public async Task<IActionResult> Live(DateOnly? date, int? departmentId, string? status, AttendanceMethod? method, string? search, CancellationToken ct) =>
        this.ToActionResult(await dashboard.GetLiveActivityAsync(date, new LiveActivityFilter(departmentId, status, method, search), ct));
}
