using IIPL.Application.Authorization;
using IIPL.Application.Locations;
using IIPL.Application.Organization;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

[HasPermission(Permissions.Locations.View)]
public sealed class OfficeLocationsController(IOfficeLocationService locations, IOrganizationService organization) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await locations.ListAsync(ct));

    [HasPermission(Permissions.Locations.Manage), HttpGet]
    public async Task<IActionResult> Edit(int? id, CancellationToken ct)
    {
        ViewBag.Branches = (await organization.ListBranchesAsync(ct)).Where(b => b.IsActive).ToList();
        if (id is null)
        {
            return View(new OfficeLocationInput(null, string.Empty, null, null, 0, 0));
        }

        var o = await locations.GetAsync(id.Value, ct);
        return o is null
            ? NotFound()
            : View(new OfficeLocationInput(o.Id, o.Name, o.Address, o.BranchId, o.Latitude, o.Longitude, o.RadiusMeters, o.MaxAccuracyMeters, o.RowVersion));
    }

    [HasPermission(Permissions.Locations.Manage), HttpPost]
    public async Task<IActionResult> Edit(OfficeLocationInput input, CancellationToken ct)
    {
        var result = await locations.SaveAsync(input, ct);
        if (result.IsFailure)
        {
            ModelState.AddErrors(result.Error);
            ViewBag.Branches = (await organization.ListBranchesAsync(ct)).Where(b => b.IsActive).ToList();
            return View(input);
        }

        TempData["Success"] = "Office location saved.";
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Locations.Manage), HttpPost]
    public async Task<IActionResult> SetActive(int id, bool isActive, CancellationToken ct)
    {
        var result = await locations.SetActiveAsync(id, isActive, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Office location updated." : result.Error.Message;
        return RedirectToAction(nameof(Index));
    }
}
