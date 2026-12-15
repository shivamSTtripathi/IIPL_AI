using IIPL.Application.Authorization;
using IIPL.Application.Dependencies;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>
/// Phase 2 — Dependency management: module and task dependencies of a project, proposals and their approval, and dependency analysis
/// (critical employees, single-owner modules, bottlenecks, delay impact). Rights are checked per project by the services.
/// </summary>
[HasPermission(Permissions.Projects.View)]
public sealed class DependenciesController(IDependencyService dependencies, IDependencyAnalysisService analysis) : Controller
{
    /// <summary>Project picker for the sidebar entry.</summary>
    [HttpGet("Dependencies")]
    [HasPermission(Permissions.Projects.ViewDependencies)]
    public async Task<IActionResult> Overview(CancellationToken ct) => View(await dependencies.OverviewAsync(ct));

    [HttpGet("Projects/{projectId:int}/Dependencies")]
    public async Task<IActionResult> Index(int projectId, int? impactEmployeeId, int delayDays = 5, CancellationToken ct = default)
    {
        var list = await dependencies.ListAsync(projectId, ct);
        if (list.IsFailure)
        {
            return Fail(list.Error);
        }

        var result = await analysis.AnalyzeAsync(projectId, ct);
        ViewBag.Analysis = result.IsSuccess ? result.Value : null;
        ViewBag.DelayDays = Math.Clamp(delayDays, 0, 365);
        ViewBag.ImpactEmployeeId = impactEmployeeId;
        if (impactEmployeeId is { } employeeId)
        {
            var impact = await analysis.DelayImpactAsync(projectId, employeeId, delayDays, ct);
            ViewBag.Impact = impact.IsSuccess ? impact.Value : null;
            if (impact.IsFailure)
            {
                TempData["Error"] = impact.Error.Message;
            }
        }

        return View(list.Value);
    }

    [HttpPost("Projects/{projectId:int}/Dependencies/Add")]
    public async Task<IActionResult> Add(int projectId, DependencyKind kind, int dependentId, int prerequisiteId, string? note, string? returnUrl,
        CancellationToken ct)
    {
        var result = await dependencies.AddAsync(projectId, new DependencyInput(kind, dependentId, prerequisiteId, note), ct);
        return Done(result.IsSuccess ? Result.Success() : result.Error, "Dependency saved.", projectId, returnUrl);
    }

    [HttpPost("Projects/{projectId:int}/Dependencies/{kind}/{id:int}/Approve")]
    public async Task<IActionResult> Approve(int projectId, DependencyKind kind, int id, string? returnUrl, CancellationToken ct) =>
        Done(await dependencies.ApproveAsync(projectId, kind, id, ct), "Dependency approved.", projectId, returnUrl);

    [HttpPost("Projects/{projectId:int}/Dependencies/{kind}/{id:int}/Reject")]
    public async Task<IActionResult> Reject(int projectId, DependencyKind kind, int id, string? reason, string? returnUrl, CancellationToken ct) =>
        Done(await dependencies.RejectAsync(projectId, kind, id, reason, ct), "Dependency proposal rejected.", projectId, returnUrl);

    [HttpPost("Projects/{projectId:int}/Dependencies/{kind}/{id:int}/Remove")]
    public async Task<IActionResult> Remove(int projectId, DependencyKind kind, int id, string? returnUrl, CancellationToken ct) =>
        Done(await dependencies.RemoveAsync(projectId, kind, id, ct), "Dependency removed. It stays in the activity history.", projectId, returnUrl);

    private IActionResult Fail(Error error) => error.Type == ErrorType.NotFound ? NotFound() : Forbid();

    private IActionResult Done(Result result, string success, int projectId, string? returnUrl)
    {
        if (result.IsFailure && result.Error.Type == ErrorType.NotFound)
        {
            return NotFound();
        }

        if (result.IsFailure && result.Error.Type == ErrorType.Forbidden)
        {
            return Forbid();
        }

        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? success : OrganizationController.FormatError(result.Error);
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index), new { projectId });
    }
}
