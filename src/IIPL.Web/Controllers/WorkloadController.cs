using IIPL.Application.Authorization;
using IIPL.Application.Workload;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Phase 2 Step 9 — workload analytics for the employees the user may monitor. Charts load from <c>/web-api/workload</c>.</summary>
[HasPermission(Permissions.Projects.ViewEmployeeWorkReports)]
public sealed class WorkloadController(IWorkloadService workload) : Controller
{
    public async Task<IActionResult> Index(int? departmentId, CancellationToken ct)
    {
        var result = await workload.AnalyzeAsync(new WorkloadFilter(departmentId), ct);
        return result.IsSuccess ? View(result.Value) : Forbid();
    }
}

[ApiController]
[Route("web-api/workload")]
[HasPermission(Permissions.Projects.ViewEmployeeWorkReports)]
public sealed class WorkloadApiController(IWorkloadService workload) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(int? departmentId, CancellationToken ct) =>
        this.ToActionResult(await workload.AnalyzeAsync(new WorkloadFilter(departmentId), ct));
}
