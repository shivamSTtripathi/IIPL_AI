using IIPL.API.Infrastructure;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Dependencies;
using IIPL.Application.ProjectMonitoring;
using IIPL.Application.Projects;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.API.Controllers;

/// <summary>Phase 2 — project work for mobile/API clients: projects in scope, own tasks, task progress and daily work updates.</summary>
[ApiController]
[Route("api/v1")]
[HasPermission(Permissions.Projects.View)]
public sealed class ProjectWorkController(IProjectService projects, IProjectTaskService tasks, IWorkUpdateService work, ICurrentUser currentUser,
    IProjectMonitoringService monitoring, IDependencyService dependencies)
    : ControllerBase
{
    /// <summary>Projects visible to the caller.</summary>
    [HttpGet("projects")]
    public async Task<IActionResult> Projects(string? search, bool mine = false, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        Ok(await projects.ListAsync(new ProjectFilter(search, null, null, false, mine, page, pageSize), ct));

    /// <summary>Tasks assigned to the caller (open ones by default).</summary>
    [HttpGet("my-tasks"), HasPermission(Permissions.Projects.UpdateOwnTasks)]
    public async Task<IActionResult> MyTasks(bool includeClosed = false, int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        Ok(await tasks.ListAsync(new TaskFilter(AssigneeId: currentUser.EmployeeId ?? -1, OpenOnly: !includeClosed, Page: page, PageSize: pageSize), ct));

    [HttpPost("my-tasks/{id:int}/progress"), HasPermission(Permissions.Projects.UpdateOwnTasks)]
    public async Task<IActionResult> Progress(int id, TaskProgressRequest request, CancellationToken ct) =>
        this.ToActionResult(await tasks.UpdateProgressAsync(id, request.Percent, request.Note, ct));

    [HttpPost("work-updates"), HasPermission(Permissions.Projects.UpdateOwnTasks)]
    public async Task<IActionResult> WorkUpdate(WorkUpdateInput input, CancellationToken ct) => this.ToActionResult(await work.SubmitAsync(input, ct));

    /// <summary>Monitoring view of one project: progress, team, module assignments, task totals and deadlines (Projects.ViewReports or its manager).</summary>
    [HttpGet("projects/{id:int}/monitoring")]
    public async Task<IActionResult> Monitoring(int id, CancellationToken ct) => this.ToActionResult(await monitoring.GetProjectAsync(id, ct));

    /// <summary>Prerequisites and dependents of one task (anyone who can see the project).</summary>
    [HttpGet("tasks/{id:int}/dependencies")]
    public async Task<IActionResult> TaskDependencies(int id, CancellationToken ct) => this.ToActionResult(await dependencies.ForTaskAsync(id, ct));

    /// <summary>Proposes "my task waits for another task"; it stays Proposed until a manager approves it (managers add it directly).</summary>
    [HttpPost("projects/{projectId:int}/task-dependencies")]
    public async Task<IActionResult> AddTaskDependency(int projectId, TaskDependencyRequest request, CancellationToken ct) =>
        this.ToActionResult(await dependencies.AddAsync(projectId, new DependencyInput(DependencyKind.Task, request.TaskId, request.DependsOnTaskId, request.Note), ct));
}

public sealed record TaskProgressRequest(int Percent, string? Note);

public sealed record TaskDependencyRequest(int TaskId, int DependsOnTaskId, string? Note);
