using IIPL.Application.Authorization;
using IIPL.Application.Projects;
using IIPL.Domain.Projects;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

/// <summary>JSON endpoints for project pages. Every result is limited to the caller's project scope.</summary>
[ApiController]
[Route("web-api/projects")]
[HasPermission(Permissions.Projects.View)]
public sealed class ProjectsApiController(IProjectService projects, IProjectModuleService modules) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? search, ProjectStatus? status, int? departmentId, bool archived = false, bool mine = false, int page = 1,
        int pageSize = 20, CancellationToken ct = default) =>
        Ok(await projects.ListAsync(new ProjectFilter(search, status, departmentId, archived, mine, page, pageSize), ct));

    /// <summary>Active, non-archived projects for assignment pickers. New projects appear here as soon as they are created.</summary>
    [HttpGet("assignable")]
    public async Task<IActionResult> Assignable(CancellationToken ct) => Ok(await projects.ListAssignableAsync(ct));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => this.ToActionResult(await projects.GetAsync(id, ct));

    [HttpGet("{id:int}/modules")]
    public async Task<IActionResult> Modules(int id, CancellationToken ct) => this.ToActionResult(await modules.ListAsync(id, ct));

    [HttpGet("{id:int}/modules/{moduleId:int}")]
    public async Task<IActionResult> Module(int id, int moduleId, CancellationToken ct) => this.ToActionResult(await modules.GetAsync(id, moduleId, ct));

    [HttpGet("{id:int}/activity")]
    public async Task<IActionResult> Activity(int id, int take = 50, CancellationToken ct = default) => Ok(await projects.GetActivityAsync(id, take, ct));

    /// <summary>Employee picker (active, probation and notice-period employees).</summary>
    [HttpGet("employees"), HasPermission(Permissions.Projects.AssignEmployees)]
    public async Task<IActionResult> Employees(string? search, CancellationToken ct) => Ok(await projects.SearchEmployeesAsync(search, ct));
}
