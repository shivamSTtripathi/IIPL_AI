using IIPL.Application.Authorization;
using IIPL.Application.ProjectGraph;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Phase 2 Step 8 — interactive dependency graph. The page loads its data from <c>/web-api/dependency-graph</c>.</summary>
[HasPermission(Permissions.Projects.ViewDependencies)]
public sealed class DependencyGraphController : Controller
{
    public IActionResult Index() => View();
}

/// <summary>Graph data: nodes, edges, hierarchy layers and insights, filtered on the server.</summary>
[ApiController]
[Route("web-api/dependency-graph")]
[HasPermission(Permissions.Projects.ViewDependencies)]
public sealed class DependencyGraphApiController(IDependencyGraphService graph) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(int? projectId, int? employeeId, int? moduleId, string? status, CancellationToken ct) =>
        this.ToActionResult(await graph.GetAsync(new GraphFilter(projectId, employeeId, moduleId, string.IsNullOrWhiteSpace(status) ? null : status), ct));
}
