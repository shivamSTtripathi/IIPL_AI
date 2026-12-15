using IIPL.Application.Authorization;
using IIPL.Application.Projects;
using IIPL.Domain.Projects;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Phase 2 — Project master: projects, status, project manager and member assignment.</summary>
[HasPermission(Permissions.Projects.View)]
public sealed class ProjectsController(IProjectService projects, IProjectModuleService modules, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(string? search, ProjectStatus? status, int? departmentId, bool archived = false, bool mine = false,
        int page = 1, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.Status = status;
        ViewBag.DepartmentId = departmentId;
        ViewBag.Archived = archived;
        ViewBag.Mine = mine;
        ViewBag.Lookups = await projects.GetLookupsAsync(ct);
        return View(await projects.ListAsync(new ProjectFilter(search, status, departmentId, archived, mine, page, 20), ct));
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await projects.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.Type == ErrorType.NotFound ? NotFound() : Forbid();
        }

        if (result.Value.Access.CanAssignMembers)
        {
            ViewBag.Employees = await projects.SearchEmployeesAsync(null, ct);
        }

        var moduleList = await modules.ListAsync(id, ct);
        ViewBag.Modules = moduleList.IsSuccess ? moduleList.Value.Modules : [];

        return View(result.Value);
    }

    [HasPermission(Permissions.Projects.Create), HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Lookups = await projects.GetLookupsAsync(ct);
        ViewBag.CanChangeManager = true;
        return View("Edit", new ProjectFormModel { StartDate = Shared.Time.IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime) });
    }

    [HasPermission(Permissions.Projects.Create), HttpPost]
    public async Task<IActionResult> Create(ProjectFormModel model, CancellationToken ct)
    {
        var result = await projects.CreateAsync(model.ToInput(), ct);
        if (result.IsFailure)
        {
            ModelState.AddErrors(result.Error);
            ViewBag.Lookups = await projects.GetLookupsAsync(ct);
            ViewBag.CanChangeManager = true;
            return View("Edit", model);
        }

        TempData["Success"] = "Project created. It is now available for employee assignment.";
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await projects.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.Type == ErrorType.NotFound ? NotFound() : Forbid();
        }

        if (!result.Value.Access.CanEdit)
        {
            return Forbid();
        }

        if (result.Value.IsArchived)
        {
            TempData["Error"] = "Archived projects are read-only. Restore the project first.";
            return RedirectToAction(nameof(Details), new { id });
        }

        ViewBag.Lookups = await projects.GetLookupsAsync(ct);
        ViewBag.CanChangeManager = result.Value.Access.CanManage;
        ViewBag.ManagerName = result.Value.ProjectManagerName;
        return View(ProjectFormModel.From(result.Value));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, ProjectFormModel model, CancellationToken ct)
    {
        var result = await projects.UpdateAsync(id, model.ToInput(), ct);
        if (result.IsFailure)
        {
            if (result.Error.Type == ErrorType.Forbidden && result.Error.Code != "Project.ManagerForbidden")
            {
                return Forbid();
            }

            ModelState.AddErrors(result.Error);
            var current = await projects.GetAsync(id, ct);
            ViewBag.Lookups = await projects.GetLookupsAsync(ct);
            ViewBag.CanChangeManager = current.IsSuccess && current.Value.Access.CanManage;
            ViewBag.ManagerName = current.IsSuccess ? current.Value.ProjectManagerName : null;
            model.Id = id;
            return View(model);
        }

        TempData["Success"] = "Project updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Status(int id, ProjectStatus status, CancellationToken ct) =>
        Done(await projects.ChangeStatusAsync(id, status, ct), "Status updated.", id);

    [HasPermission(Permissions.Projects.Manage), HttpPost]
    public async Task<IActionResult> SetActive(int id, bool isActive, CancellationToken ct) =>
        Done(await projects.SetActiveAsync(id, isActive, ct), isActive ? "Project activated." : "Project deactivated. It is hidden from assignment screens.", id);

    [HasPermission(Permissions.Projects.Manage), HttpPost]
    public async Task<IActionResult> Archive(int id, CancellationToken ct) =>
        Done(await projects.ArchiveAsync(id, ct), "Project archived.", id);

    [HasPermission(Permissions.Projects.Manage), HttpPost]
    public async Task<IActionResult> Restore(int id, CancellationToken ct) =>
        Done(await projects.RestoreAsync(id, ct), "Project restored.", id);

    [HttpPost]
    public async Task<IActionResult> AddMember(int id, int employeeId, ProjectMemberRole role, string? responsibility, DateOnly? assignedOn, CancellationToken ct) =>
        Done(await projects.AddMemberAsync(id, new ProjectMemberInput(employeeId, role, responsibility, assignedOn), ct), "Employee assigned to the project.", id);

    [HttpPost]
    public async Task<IActionResult> UpdateMember(int id, int memberId, ProjectMemberRole role, string? responsibility, CancellationToken ct) =>
        Done(await projects.UpdateMemberAsync(id, memberId, role, responsibility, ct), "Assignment updated.", id);

    [HttpPost]
    public async Task<IActionResult> ReleaseMember(int id, int memberId, DateOnly? releasedOn, string? reason, CancellationToken ct) =>
        Done(await projects.ReleaseMemberAsync(id, memberId, releasedOn, reason, ct), "Employee released from the project. The assignment stays in the history.", id);

    private IActionResult Done(Result result, string success, int id)
    {
        if (result.IsFailure && result.Error.Type == ErrorType.Forbidden)
        {
            return Forbid();
        }

        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? success : OrganizationController.FormatError(result.Error);
        return RedirectToAction(nameof(Details), new { id });
    }

    private IActionResult Done<T>(Result<T> result, string success, int id) =>
        Done(result.IsSuccess ? Result.Success() : Result.Failure(result.Error), success, id);
}
