using IIPL.Application.Authorization;
using IIPL.Application.Employees;
using IIPL.Domain.Organization;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

[HasPermission(Permissions.Employees.View)]
public sealed class EmployeesController(IEmployeeService employees, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(string? search, int? departmentId, EmploymentStatus? status, int page = 1, CancellationToken ct = default)
    {
        var result = await employees.ListAsync(new EmployeeFilter(search, departmentId, null, status, page, 20), ct);
        if (result.IsFailure)
        {
            return Forbid();
        }

        ViewBag.Lookups = await employees.GetLookupsAsync(ct);
        ViewBag.Search = search;
        ViewBag.DepartmentId = departmentId;
        ViewBag.Status = status;
        return View(result.Value);
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await employees.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.ToStatusCode() == StatusCodes.Status403Forbidden ? Forbid() : NotFound();
        }

        ViewBag.Lookups = await employees.GetLookupsAsync(ct);
        return View(result.Value);
    }

    [HasPermission(Permissions.Employees.Manage), HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var lookups = await employees.GetLookupsAsync(ct);
        ViewBag.Lookups = lookups;
        ViewBag.NextCode = await employees.PreviewNextCodeAsync(ct);
        var model = new EmployeeFormModel
        {
            DateOfJoining = Shared.Time.IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime),
            ShiftId = lookups.Shifts.Count > 0 ? lookups.Shifts[0].Id : 0,
            AttendancePolicyId = lookups.Policies.Count > 0 ? lookups.Policies[0].Id : 0,
            Roles = ["Employee"],
        };
        return View("Edit", model);
    }

    [HasPermission(Permissions.Employees.Manage), HttpPost]
    public async Task<IActionResult> Create(EmployeeFormModel model, CancellationToken ct)
    {
        var result = await employees.CreateAsync(new CreateEmployeeInput(model.ToInput(), model.InitialPassword ?? string.Empty, model.Roles), ct);
        if (result.IsFailure)
        {
            ModelState.AddErrors(result.Error);
            ViewBag.Lookups = await employees.GetLookupsAsync(ct);
            ViewBag.NextCode = await employees.PreviewNextCodeAsync(ct);
            return View("Edit", model);
        }

        TempData["Success"] = "Employee created. Share the initial password privately; they must change it at first sign-in.";
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    [HasPermission(Permissions.Employees.Manage), HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await employees.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.ToStatusCode() == StatusCodes.Status403Forbidden ? Forbid() : NotFound();
        }

        ViewBag.Lookups = await employees.GetLookupsAsync(ct);
        return View(EmployeeFormModel.From(result.Value));
    }

    [HasPermission(Permissions.Employees.Manage), HttpPost]
    public async Task<IActionResult> Edit(int id, EmployeeFormModel model, CancellationToken ct)
    {
        var result = await employees.UpdateAsync(id, model.ToInput(), ct);
        if (result.IsFailure)
        {
            ModelState.AddErrors(result.Error);
            ViewBag.Lookups = await employees.GetLookupsAsync(ct);
            model.Id = id;
            return View(model);
        }

        TempData["Success"] = "Employee updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HasPermission(Permissions.Employees.Manage), HttpPost]
    public async Task<IActionResult> Roles(int id, List<string>? roles, CancellationToken ct)
    {
        var result = await employees.SetRolesAsync(id, roles ?? [], ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Roles updated." : result.Error.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HasPermission(Permissions.Employees.Manage), HttpPost]
    public async Task<IActionResult> Status(int id, EmploymentStatus status, DateOnly? dateOfExit, CancellationToken ct)
    {
        var result = await employees.ChangeStatusAsync(id, status, dateOfExit, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Status updated." : result.Error.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HasPermission(Permissions.Employees.Manage), HttpPost]
    public async Task<IActionResult> ResetPassword(int id, string newPassword, CancellationToken ct)
    {
        var result = await employees.ResetPasswordAsync(id, newPassword ?? string.Empty, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Password reset. The employee must change it at next sign-in." : result.Error.Message;
        return RedirectToAction(nameof(Details), new { id });
    }
}
