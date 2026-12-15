using IIPL.Application.Authorization;
using IIPL.Application.Dependencies;
using IIPL.Application.ProjectMonitoring;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

/// <summary>Project statistics for the management dashboard. Scoped to the projects and employees the caller can see.</summary>
[ApiController]
[Route("web-api/project-dashboard")]
[HasPermission(Permissions.Projects.ViewReports)]
public sealed class ProjectDashboardApiController(IProjectMonitoringService monitoring, IDependencyAnalysisService analysis) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct) => this.ToActionResult(await monitoring.GetSummaryAsync(ct));

    [HttpGet("projects")]
    public async Task<IActionResult> Projects(CancellationToken ct) => this.ToActionResult(await monitoring.GetProjectProgressAsync(ct));

    [HttpGet("employees")]
    public async Task<IActionResult> Employees(int take = 10, CancellationToken ct = default) => this.ToActionResult(await monitoring.GetEmployeeLoadAsync(take, ct));

    /// <summary>Critical dependencies, bottlenecks and critical employees across open projects (Step 7).</summary>
    [HttpGet("dependencies")]
    public async Task<IActionResult> Dependencies(int take = 6, CancellationToken ct = default) => this.ToActionResult(await analysis.DashboardAsync(take, ct));

    [HttpGet("tasks")]
    public async Task<IActionResult> Tasks(CancellationToken ct)
    {
        var summary = await monitoring.GetSummaryAsync(ct);
        return summary.IsFailure ? this.ToActionResult(summary) : Ok(new { summary.Value.Tasks, summary.Value.Tasks.Open, summary.Value.Tasks.CompletionPercent, summary.Value.OverallProgress });
    }
}
