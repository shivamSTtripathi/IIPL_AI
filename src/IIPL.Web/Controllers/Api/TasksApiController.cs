using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Projects;
using IIPL.Domain.Projects;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

/// <summary>JSON endpoints for task pages and "My work". Results are limited to the caller's project scope.</summary>
[ApiController]
[Route("web-api/tasks")]
[HasPermission(Permissions.Projects.View)]
public sealed class TasksApiController(IProjectTaskService tasks, IWorkUpdateService work, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int? projectId, int? moduleId, ProjectTaskStatus? status, string? search, bool mine = false, bool open = false,
        bool overdue = false, int page = 1, int pageSize = 25, CancellationToken ct = default) =>
        Ok(await tasks.ListAsync(new TaskFilter(projectId, moduleId, status, mine ? currentUser.EmployeeId ?? -1 : null, search, open, overdue, page, pageSize), ct));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => this.ToActionResult(await tasks.GetAsync(id, ct));

    [HttpGet("~/web-api/my-work"), HasPermission(Permissions.Projects.UpdateOwnTasks)]
    public async Task<IActionResult> MyWork(CancellationToken ct) => Ok(await work.GetMyWorkAsync(ct));

    [HttpGet("~/web-api/my-work/updates"), HasPermission(Permissions.Projects.UpdateOwnTasks)]
    public async Task<IActionResult> MyUpdates(DateOnly from, DateOnly to, CancellationToken ct) => Ok(await work.ListMineAsync(from, to, ct));
}
