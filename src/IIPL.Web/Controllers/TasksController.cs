using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Dependencies;
using IIPL.Application.Projects;
using IIPL.Domain.Projects;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Phase 2 — Task management: planning and assignment (managers) and the task workflow (managers and assignees).</summary>
[HasPermission(Permissions.Projects.View)]
public sealed class TasksController(IProjectTaskService tasks, IProjectService projects, IProjectModuleService modules, ICurrentUser currentUser,
    IDependencyService dependencies) : Controller
{
    public async Task<IActionResult> Index(int? projectId, int? moduleId, ProjectTaskStatus? status, string? search, bool mine = false, bool open = false,
        bool overdue = false, int page = 1, CancellationToken ct = default)
    {
        ViewBag.ProjectId = projectId;
        ViewBag.ModuleId = moduleId;
        ViewBag.Status = status;
        ViewBag.Search = search;
        ViewBag.Mine = mine;
        ViewBag.Open = open;
        ViewBag.Overdue = overdue;
        ViewBag.Projects = await projects.ListAssignableAsync(ct);
        if (projectId is { } pid)
        {
            var list = await modules.ListAsync(pid, ct);
            ViewBag.ModuleList = list.IsSuccess ? list.Value : null;
        }

        var assignee = mine ? currentUser.EmployeeId ?? -1 : (int?)null;
        return View(await tasks.ListAsync(new TaskFilter(projectId, moduleId, status, assignee, search, open, overdue, page, 25), ct));
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await tasks.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return Fail(result.Error);
        }

        if (result.Value.Rights.CanManage)
        {
            var lookups = await tasks.GetFormLookupsAsync(result.Value.ProjectId, ct);
            var assigned = result.Value.CurrentAssignees.Select(a => a.EmployeeId).ToHashSet();
            ViewBag.Members = lookups.IsSuccess ? lookups.Value.Members.Where(m => !assigned.Contains(m.Id)).ToList() : [];
        }

        var deps = await dependencies.ForTaskAsync(id, ct);
        ViewBag.Dependencies = deps.IsSuccess ? deps.Value : null;

        return View(result.Value);
    }

    [HttpGet]
    public async Task<IActionResult> Create(int projectId, int? moduleId, CancellationToken ct)
    {
        var lookups = await tasks.GetFormLookupsAsync(projectId, ct);
        if (lookups.IsFailure)
        {
            return Fail(lookups.Error);
        }

        ViewBag.Lookups = lookups.Value;
        return View("Edit", new TaskFormModel { ProjectId = projectId, ModuleId = moduleId ?? 0 });
    }

    [HttpPost]
    public async Task<IActionResult> Create(TaskFormModel model, CancellationToken ct)
    {
        var result = await tasks.CreateAsync(model.ToInput(), ct);
        if (result.IsFailure)
        {
            if (result.Error.Type is ErrorType.Forbidden or ErrorType.NotFound && result.Error.Code != "Task.Module")
            {
                return Fail(result.Error);
            }

            ModelState.AddErrors(result.Error);
            var lookups = await tasks.GetFormLookupsAsync(model.ProjectId, ct);
            if (lookups.IsFailure)
            {
                return Fail(lookups.Error);
            }

            ViewBag.Lookups = lookups.Value;
            return View("Edit", model);
        }

        TempData["Success"] = "Task created.";
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await tasks.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return Fail(result.Error);
        }

        if (!result.Value.Rights.CanManage)
        {
            return Forbid();
        }

        ViewBag.Task = result.Value;
        return View(TaskFormModel.From(result.Value));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, TaskFormModel model, CancellationToken ct)
    {
        var result = await tasks.UpdateAsync(id, model.ToInput(), model.RowVersionBytes(), ct);
        if (result.IsFailure)
        {
            if (result.Error.Type is ErrorType.Forbidden or ErrorType.NotFound)
            {
                return Fail(result.Error);
            }

            ModelState.AddErrors(result.Error);
            var current = await tasks.GetAsync(id, ct);
            ViewBag.Task = current.IsSuccess ? current.Value : null;
            model.Id = id;
            return View(model);
        }

        TempData["Success"] = "Task updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Status(int id, ProjectTaskStatus status, string? note, string? returnUrl, bool overrideDependencies,
        CancellationToken ct) =>
        Done(await tasks.ChangeStatusAsync(id, status, note, overrideDependencies, ct),
            status == ProjectTaskStatus.Blocked ? "Blocker reported. The project manager can see it on the task." : $"Task moved to {ProjectLabels.Of(status)}.",
            id, returnUrl);

    [HttpPost]
    public async Task<IActionResult> Progress(int id, int percent, string? note, string? returnUrl, CancellationToken ct) =>
        Done(await tasks.UpdateProgressAsync(id, percent, note, ct), $"Progress set to {percent}%.", id, returnUrl);

    [HttpPost]
    public async Task<IActionResult> Comment(int id, string? text, string? returnUrl, CancellationToken ct) =>
        Done(await tasks.CommentAsync(id, text ?? string.Empty, ct), "Comment added.", id, returnUrl);

    [HttpPost]
    public async Task<IActionResult> Assign(int id, int employeeId, bool isPrimary, CancellationToken ct) =>
        Done(await tasks.AssignAsync(id, employeeId, isPrimary, ct), isPrimary ? "Primary assignee set." : "Employee assigned to the task.", id, null);

    [HttpPost]
    public async Task<IActionResult> ReleaseAssignment(int id, int assignmentId, CancellationToken ct) =>
        Done(await tasks.ReleaseAssignmentAsync(id, assignmentId, ct), "Employee unassigned. The assignment stays in the history.", id, null);

    private IActionResult Fail(Error error) => error.Type == ErrorType.NotFound ? NotFound() : Forbid();

    private IActionResult Done(Result result, string success, int id, string? returnUrl)
    {
        if (result.IsFailure && result.Error.Type is ErrorType.Forbidden or ErrorType.NotFound)
        {
            return Fail(result.Error);
        }

        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? success : OrganizationController.FormatError(result.Error);
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Details), new { id });
    }
}
