using IIPL.Application.Authorization;
using IIPL.Application.Scheduling;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

[HasPermission(Permissions.Shifts.View)]
public sealed class ShiftsController(IShiftService shifts) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        ViewBag.Policies = await shifts.ListPoliciesAsync(ct);
        return View(await shifts.ListShiftsAsync(ct));
    }

    [HasPermission(Permissions.Shifts.Manage), HttpPost]
    public async Task<IActionResult> SaveShift(ShiftInput input, List<DayOfWeek>? offDays, CancellationToken ct)
    {
        var days = Domain.Scheduling.WeekDays.None;
        foreach (var d in offDays ?? [])
        {
            days |= Domain.Scheduling.WeekDaysExtensions.ToFlag(d);
        }

        var result = await shifts.SaveShiftAsync(input with { WeeklyOffDays = days }, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Shift saved." : OrganizationController.FormatError(result.Error);
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Shifts.Manage), HttpPost]
    public async Task<IActionResult> SavePolicy(PolicyInput input, CancellationToken ct)
    {
        var result = await shifts.SavePolicyAsync(input, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Policy saved." : OrganizationController.FormatError(result.Error);
        return RedirectToAction(nameof(Index));
    }
}
