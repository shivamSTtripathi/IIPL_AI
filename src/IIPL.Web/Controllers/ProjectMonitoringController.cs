using IIPL.Application.Authorization;
using IIPL.Application.ProjectMonitoring;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Phase 2 — Project monitoring: progress, team, module assignments, task totals and deadlines per project.</summary>
[HasPermission(Permissions.Projects.ViewReports)]
public sealed class ProjectMonitoringController(IProjectMonitoringService monitoring) : Controller
{
    public async Task<IActionResult> Index(bool closed = false, CancellationToken ct = default)
    {
        var result = await monitoring.ListProjectsAsync(closed, ct);
        if (result.IsFailure)
        {
            return Forbid();
        }

        ViewBag.Closed = closed;
        return View(result.Value);
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await monitoring.GetProjectAsync(id, ct);
        return result.IsSuccess ? View(result.Value) : result.Error.Type == ErrorType.NotFound ? NotFound() : Forbid();
    }
}

/// <summary>Phase 2 — Employee work monitoring: projects, modules, tasks, work updates and workload per employee.</summary>
[HasPermission(Permissions.Projects.ViewEmployeeWorkReports)]
public sealed class EmployeeWorkController(IProjectMonitoringService monitoring) : Controller
{
    public async Task<IActionResult> Index(string? search, CancellationToken ct)
    {
        var result = await monitoring.ListEmployeesAsync(search, ct);
        if (result.IsFailure)
        {
            return Forbid();
        }

        ViewBag.Search = search;
        return View(result.Value);
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await monitoring.GetEmployeeAsync(id, ct);
        return result.IsSuccess ? View(result.Value) : result.Error.Type == ErrorType.NotFound ? NotFound() : Forbid();
    }
}
