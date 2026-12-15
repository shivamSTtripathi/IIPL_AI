using IIPL.Application.Authorization;
using IIPL.Application.Dependencies;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

/// <summary>Phase 2 Step 7 — dependency data and commands for the web client. Rights are checked per project by the services.</summary>
[ApiController]
[Route("web-api/dependencies")]
[HasPermission(Permissions.Projects.View)]
public sealed class DependenciesApiController(IDependencyService dependencies, IDependencyAnalysisService analysis) : ControllerBase
{
    [HttpGet, HasPermission(Permissions.Projects.ViewDependencies)]
    public async Task<IActionResult> Overview(CancellationToken ct) => Ok(await dependencies.OverviewAsync(ct));

    [HttpGet("projects/{projectId:int}")]
    public async Task<IActionResult> List(int projectId, CancellationToken ct) => this.ToActionResult(await dependencies.ListAsync(projectId, ct));

    [HttpGet("projects/{projectId:int}/analysis")]
    public async Task<IActionResult> Analysis(int projectId, CancellationToken ct) => this.ToActionResult(await analysis.AnalyzeAsync(projectId, ct));

    [HttpGet("projects/{projectId:int}/impact")]
    public async Task<IActionResult> Impact(int projectId, int employeeId, int delayDays = 5, CancellationToken ct = default) =>
        this.ToActionResult(await analysis.DelayImpactAsync(projectId, employeeId, delayDays, ct));

    [HttpGet("projects/{projectId:int}/modules/{moduleId:int}")]
    public async Task<IActionResult> Module(int projectId, int moduleId, CancellationToken ct) =>
        this.ToActionResult(await dependencies.ForModuleAsync(projectId, moduleId, ct));

    [HttpGet("tasks/{taskId:int}")]
    public async Task<IActionResult> Task(int taskId, CancellationToken ct) => this.ToActionResult(await dependencies.ForTaskAsync(taskId, ct));

    [HttpPost("projects/{projectId:int}")]
    public async Task<IActionResult> Add(int projectId, DependencyInput input, CancellationToken ct) =>
        this.ToActionResult(await dependencies.AddAsync(projectId, input, ct));

    [HttpPost("projects/{projectId:int}/{kind}/{id:int}/approve")]
    public async Task<IActionResult> Approve(int projectId, DependencyKind kind, int id, CancellationToken ct) =>
        this.ToActionResult(await dependencies.ApproveAsync(projectId, kind, id, ct));

    [HttpPost("projects/{projectId:int}/{kind}/{id:int}/reject")]
    public async Task<IActionResult> Reject(int projectId, DependencyKind kind, int id, string? reason, CancellationToken ct) =>
        this.ToActionResult(await dependencies.RejectAsync(projectId, kind, id, reason, ct));

    [HttpDelete("projects/{projectId:int}/{kind}/{id:int}")]
    public async Task<IActionResult> Remove(int projectId, DependencyKind kind, int id, CancellationToken ct) =>
        this.ToActionResult(await dependencies.RemoveAsync(projectId, kind, id, ct));
}
