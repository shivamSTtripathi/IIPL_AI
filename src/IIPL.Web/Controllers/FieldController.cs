using IIPL.Application.Authorization;
using IIPL.Application.Field;
using IIPL.Domain.Field;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

public sealed class FieldController(IFieldService field, TimeProvider clock) : Controller
{
    [HasPermission(Permissions.Field.Perform)]
    public async Task<IActionResult> My(CancellationToken ct)
    {
        var result = await field.ListMineAsync(includeHistory: true, ct);
        return View(result.IsSuccess ? result.Value : []);
    }

    [HasPermission(Permissions.Field.Assign)]
    public async Task<IActionResult> Manage(DateOnly? from, DateOnly? to, FieldAssignmentStatus? status, CancellationToken ct)
    {
        var result = await field.ListManagedAsync(new FieldAssignmentFilter(from, to, status, null), ct);
        ViewBag.Status = status;
        ViewBag.From = from;
        ViewBag.To = to;
        return View(result.IsSuccess ? result.Value : []);
    }

    [HasPermission(Permissions.Field.Assign), HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        ViewBag.Employees = await field.GetAssignableEmployeesAsync(ct);
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        return View(new FieldAssignmentInput(0, string.Empty, null, null, null, FieldAssignment.DefaultRadiusMeters, string.Empty, today, new TimeOnly(11, 0), new TimeOnly(13, 0)));
    }

    [HasPermission(Permissions.Field.Assign), HttpPost]
    public async Task<IActionResult> Create(FieldAssignmentInput input, CancellationToken ct)
    {
        var result = await field.CreateAsync(input, ct);
        if (result.IsFailure)
        {
            ModelState.AddErrors(result.Error);
            ViewBag.Employees = await field.GetAssignableEmployeesAsync(ct);
            return View(input);
        }

        TempData["Success"] = "Field assignment created. The employee will see it on their dashboard.";
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var result = await field.GetAsync(id, ct);
        if (result.IsFailure)
        {
            return result.Error.ToStatusCode() == StatusCodes.Status403Forbidden ? Forbid() : NotFound();
        }

        return View(result.Value);
    }

    [HasPermission(Permissions.Field.Review), HttpPost]
    public async Task<IActionResult> Review(int id, bool approved, string? comment, CancellationToken ct)
    {
        var result = await field.ReviewAsync(id, approved, comment, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? (approved ? "Visit approved." : "Visit rejected.") : result.Error.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HasPermission(Permissions.Field.Assign), HttpPost]
    public async Task<IActionResult> Cancel(int id, string? reason, CancellationToken ct)
    {
        var result = await field.CancelAsync(id, reason, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Assignment cancelled." : result.Error.Message;
        return RedirectToAction(nameof(Details), new { id });
    }
}
