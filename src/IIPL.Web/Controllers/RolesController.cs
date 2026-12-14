using IIPL.Application.Authorization;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

[HasPermission(Application.Authorization.Permissions.System.ManageRoles)]
public sealed class RolesController(IRoleAdminService roles) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewBag.AllPermissions = Application.Authorization.Permissions.All;
        return View(await roles.ListAsync(ct));
    }

    [HttpPost]
    public async Task<IActionResult> Create(string name, string? description, CancellationToken ct)
    {
        var result = await roles.CreateAsync(name ?? string.Empty, description, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Role created. Now choose its permissions." : OrganizationController.FormatError(result.Error);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> SavePermissions(int id, List<string>? permissions, CancellationToken ct)
    {
        var result = await roles.SetPermissionsAsync(id, permissions ?? [], ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Permissions saved. They apply within a minute." : result.Error.Message;
        return RedirectToAction(nameof(Index));
    }
}
