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

/// <summary>Phase 2 — Project modules: the functional parts of a project, their status and their team.</summary>
[HasPermission(Permissions.Projects.View)]
[Route("Projects/{projectId:int}/Modules")]
public sealed class ProjectModulesController(IProjectModuleService modules, IProjectTaskService tasks, IDependencyService dependencies)
    : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(int projectId, CancellationToken ct)
    {
        var result = await modules.ListAsync(projectId, ct);
        return result.IsFailure ? Fail(result.Error) : View(result.Value);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int projectId, int id, CancellationToken ct)
    {
        var result = await modules.GetAsync(projectId, id, ct);
        if (result.IsFailure)
        {
            return Fail(result.Error);
        }

        if (result.Value.Access.CanManageModules)
        {
            ViewBag.Employees = await modules.ListAssignableMembersAsync(projectId, id, ct);
        }

        ViewBag.Tasks = (await tasks.ListAsync(new TaskFilter(projectId, id, PageSize: 100), ct)).Items;
        var deps = await dependencies.ForModuleAsync(projectId, id, ct);
        ViewBag.Dependencies = deps.IsSuccess ? deps.Value : null;

        return View(result.Value);
    }

    [HttpGet("Create")]
    public async Task<IActionResult> Create(int projectId, CancellationToken ct)
    {
        var list = await modules.ListAsync(projectId, ct);
        if (list.IsFailure)
        {
            return Fail(list.Error);
        }

        if (!list.Value.Access.CanManageModules)
        {
            return Forbid();
        }

        if (list.Value.ProjectIsArchived)
        {
            TempData["Error"] = "Archived projects are read-only. Restore the project first.";
            return RedirectToAction(nameof(Index), new { projectId });
        }

        ViewBag.Project = list.Value;
        var nextOrder = list.Value.Modules.Count == 0 ? 10 : Math.Min(list.Value.Modules.Max(m => m.SortOrder) + 10, 9999);
        return View("Edit", new ModuleFormModel { ProjectId = projectId, SortOrder = nextOrder });
    }

    [HttpPost("Create")]
    public async Task<IActionResult> Create(int projectId, ModuleFormModel model, CancellationToken ct)
    {
        var result = await modules.CreateAsync(projectId, model.ToInput(), ct);
        if (result.IsFailure)
        {
            if (result.Error.Type is ErrorType.Forbidden or ErrorType.NotFound)
            {
                return Fail(result.Error);
            }

            ModelState.AddErrors(result.Error);
            ViewBag.Project = (await modules.ListAsync(projectId, ct)).Value;
            model.ProjectId = projectId;
            return View("Edit", model);
        }

        TempData["Success"] = "Module created. Assign its team below.";
        return RedirectToAction(nameof(Details), new { projectId, id = result.Value });
    }

    [HttpGet("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int projectId, int id, CancellationToken ct)
    {
        var result = await modules.GetAsync(projectId, id, ct);
        if (result.IsFailure)
        {
            return Fail(result.Error);
        }

        if (!result.Value.Access.CanManageModules)
        {
            return Forbid();
        }

        if (result.Value.ProjectIsArchived)
        {
            TempData["Error"] = "Archived projects are read-only. Restore the project first.";
            return RedirectToAction(nameof(Details), new { projectId, id });
        }

        ViewBag.Project = (await modules.ListAsync(projectId, ct)).Value;
        return View(ModuleFormModel.From(result.Value));
    }

    [HttpPost("{id:int}/Edit")]
    public async Task<IActionResult> Edit(int projectId, int id, ModuleFormModel model, CancellationToken ct)
    {
        var result = await modules.UpdateAsync(projectId, id, model.ToInput(), model.RowVersionBytes(), ct);
        if (result.IsFailure)
        {
            if (result.Error.Type is ErrorType.Forbidden or ErrorType.NotFound)
            {
                return Fail(result.Error);
            }

            ModelState.AddErrors(result.Error);
            ViewBag.Project = (await modules.ListAsync(projectId, ct)).Value;
            model.Id = id;
            model.ProjectId = projectId;
            return View(model);
        }

        TempData["Success"] = "Module updated.";
        return RedirectToAction(nameof(Details), new { projectId, id });
    }

    [HttpPost("{id:int}/Status")]
    public async Task<IActionResult> Status(int projectId, int id, ModuleStatus status, bool overrideDependencies, CancellationToken ct) =>
        Done(await modules.ChangeStatusAsync(projectId, id, status, overrideDependencies, ct), "Module status updated.", projectId, id);

    [HttpPost("{id:int}/AddMember")]
    public async Task<IActionResult> AddMember(int projectId, int id, int employeeId, string? responsibility, bool isModuleLead, DateOnly? assignedOn,
        CancellationToken ct)
    {
        var result = await modules.AddMemberAsync(projectId, id, new ModuleMemberInput(employeeId, responsibility, isModuleLead, assignedOn), ct);
        return Done(result.IsSuccess ? Result.Success() : Result.Failure(result.Error), "Employee assigned to the module.", projectId, id);
    }

    [HttpPost("{id:int}/UpdateMember")]
    public async Task<IActionResult> UpdateMember(int projectId, int id, int memberId, string? responsibility, bool isModuleLead, CancellationToken ct) =>
        Done(await modules.UpdateMemberAsync(projectId, id, memberId, responsibility, isModuleLead, ct), "Module assignment updated.", projectId, id);

    [HttpPost("{id:int}/ReleaseMember")]
    public async Task<IActionResult> ReleaseMember(int projectId, int id, int memberId, DateOnly? releasedOn, CancellationToken ct) =>
        Done(await modules.ReleaseMemberAsync(projectId, id, memberId, releasedOn, ct),
            "Employee released from the module. The assignment stays in the history.", projectId, id);

    private IActionResult Fail(Error error) => error.Type == ErrorType.NotFound ? NotFound() : Forbid();

    private IActionResult Done(Result result, string success, int projectId, int id)
    {
        if (result.IsFailure && result.Error.Type is ErrorType.Forbidden or ErrorType.NotFound)
        {
            return Fail(result.Error);
        }

        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? success : OrganizationController.FormatError(result.Error);
        return RedirectToAction(nameof(Details), new { projectId, id });
    }
}
