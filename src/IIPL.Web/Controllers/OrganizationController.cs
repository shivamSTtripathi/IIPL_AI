using IIPL.Application.Authorization;
using IIPL.Application.Organization;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Branches, departments and designations on one tabbed screen.</summary>
[HasPermission(Permissions.Organization.View)]
public sealed class OrganizationController(IOrganizationService organization) : Controller
{
    public async Task<IActionResult> Index(string tab = "departments", CancellationToken ct = default)
    {
        ViewBag.Tab = tab;
        ViewBag.Branches = await organization.ListBranchesAsync(ct);
        ViewBag.Departments = await organization.ListDepartmentsAsync(ct);
        ViewBag.Designations = await organization.ListDesignationsAsync(ct);
        return View();
    }

    [HasPermission(Permissions.Organization.Manage), HttpPost]
    public async Task<IActionResult> SaveBranch(BranchInput input, CancellationToken ct) =>
        Done(await organization.SaveBranchAsync(input, ct), "Branch saved.", "branches");

    [HasPermission(Permissions.Organization.Manage), HttpPost]
    public async Task<IActionResult> DeleteBranch(int id, CancellationToken ct) =>
        Done(await organization.DeleteBranchAsync(id, ct), "Branch deleted.", "branches");

    [HasPermission(Permissions.Organization.Manage), HttpPost]
    public async Task<IActionResult> SaveDepartment(DepartmentInput input, CancellationToken ct) =>
        Done(await organization.SaveDepartmentAsync(input, ct), "Department saved.", "departments");

    [HasPermission(Permissions.Organization.Manage), HttpPost]
    public async Task<IActionResult> SaveDesignation(DesignationInput input, CancellationToken ct) =>
        Done(await organization.SaveDesignationAsync(input, ct), "Designation saved.", "designations");

    [HasPermission(Permissions.Organization.Manage), HttpPost]
    public async Task<IActionResult> SetActive(string kind, int id, bool isActive, CancellationToken ct)
    {
        var result = kind switch
        {
            "branch" => await organization.SetBranchActiveAsync(id, isActive, ct),
            "department" => await organization.SetDepartmentActiveAsync(id, isActive, ct),
            _ => await organization.SetDesignationActiveAsync(id, isActive, ct),
        };
        return Done(result, isActive ? "Activated." : "Deactivated.", kind + (kind == "branch" ? "es" : "s"));
    }

    private RedirectToActionResult Done(Result result, string success, string tab)
    {
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? success : FormatError(result.Error);
        return RedirectToAction(nameof(Index), new { tab });
    }

    private RedirectToActionResult Done<T>(Result<T> result, string success, string tab)
    {
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? success : FormatError(result.Error);
        return RedirectToAction(nameof(Index), new { tab });
    }

    internal static string FormatError(Error error) =>
        error.ValidationErrors is { Count: > 0 } v ? string.Join(" ", v.SelectMany(kv => kv.Value)) : error.Message;
}
