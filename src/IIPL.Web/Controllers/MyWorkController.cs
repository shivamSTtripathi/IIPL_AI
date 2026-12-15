using IIPL.Application.Authorization;
using IIPL.Application.Projects;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Phase 2 — "My work": an employee's projects, modules, tasks, deadlines and daily work updates.</summary>
[HasPermission(Permissions.Projects.UpdateOwnTasks)]
public sealed class MyWorkController(IWorkUpdateService work, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await work.GetMyWorkAsync(ct));

    [HttpPost]
    public async Task<IActionResult> WorkUpdate(DateOnly? workDate, int projectId, int? moduleId, int? taskId, decimal hoursSpent, string? summary,
        string? blockers, int? progressAfter, CancellationToken ct)
    {
        var result = await work.SubmitAsync(new WorkUpdateInput(workDate, projectId, moduleId, taskId, hoursSpent, summary ?? string.Empty, blockers,
            progressAfter), ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess
            ? "Work update saved."
            : OrganizationController.FormatError(result.Error);
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> History(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var end = to ?? today;
        var start = from ?? end.AddDays(-30);
        ViewBag.From = start;
        ViewBag.To = end;
        return View(await work.ListMineAsync(start, end, ct));
    }
}
