using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Domain.Leave;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>The yearly holiday list with month-by-month working days. Everyone with the calendar can read it; Leave.ManageHolidays edits it.</summary>
[HasPermission(Permissions.Leave.ViewCalendar)]
public sealed class HolidaysController(IHolidayService holidays, IWorkingDaysService workingDays, ILeaveLookupService lookups, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(int? year, CancellationToken ct)
    {
        var y = Math.Clamp(year ?? IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime).Year, 2000, 2100);
        var list = await holidays.ListAsync(y, ct);
        if (list.IsFailure)
        {
            return Forbid();
        }

        var days = await workingDays.GetYearAsync(y, ct);
        var options = await lookups.GetAsync(ct);
        return View(new HolidaysModel(y, list.Value, days.IsSuccess ? days.Value : null,
            options.IsSuccess ? options.Value.Branches : [], options.IsSuccess ? options.Value.Departments : []));
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageHolidays)]
    public async Task<IActionResult> Save(int? id, DateOnly date, string? name, string? description, HolidayCategory category, bool isOptional, string? scope,
        CancellationToken ct)
    {
        var input = new HolidayInput(id, date, name ?? string.Empty, description, category, isOptional, ParseScope(scope));
        var result = await holidays.SaveAsync(input, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? $"Holiday \"{input.Name}\" saved." : result.Error.Message;
        return RedirectToAction(nameof(Index), new { year = date.Year });
    }

    [HttpPost, HasPermission(Permissions.Leave.ManageHolidays)]
    public async Task<IActionResult> Delete(int id, int year, CancellationToken ct)
    {
        var result = await holidays.DeleteAsync(id, ct);
        TempData[result.IsSuccess ? "Success" : "Error"] = result.IsSuccess ? "Holiday deleted." : result.Error.Message;
        return RedirectToAction(nameof(Index), new { year });
    }

    /// <summary>"" = whole organisation, "b:5" = branch 5, "d:7" = department 7.</summary>
    private static List<HolidayScopeInput>? ParseScope(string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope) || scope.Length < 3 || !int.TryParse(scope.AsSpan(2), System.Globalization.CultureInfo.InvariantCulture, out var id))
        {
            return null;
        }

        return scope[0] switch
        {
            'b' => [new HolidayScopeInput(id, null)],
            'd' => [new HolidayScopeInput(null, id)],
            _ => null,
        };
    }

    public static string ScopeValue(HolidayDto holiday) => holiday.Scopes.Count == 0 ? string.Empty
        : holiday.Scopes[0].DepartmentId is { } d ? $"d:{d}" : holiday.Scopes[0].BranchId is { } b ? $"b:{b}" : string.Empty;

    public static string ScopeLabel(HolidayDto holiday) => holiday.Scopes.Count == 0 ? "Everyone"
        : string.Join(", ", holiday.Scopes.Select(s => s.DepartmentName ?? s.BranchName ?? "Everyone"));
}
