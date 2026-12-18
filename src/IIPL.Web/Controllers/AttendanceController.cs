using IIPL.Application.Abstractions;
using IIPL.Application.Attendance;
using IIPL.Application.Authorization;
using IIPL.Application.Employees;
using IIPL.Domain.Organization;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

public sealed class AttendanceController(IAttendanceService attendance, IEmployeeService employees, ICurrentUser currentUser, TimeProvider clock) : Controller
{
    [HasPermission(Permissions.Employees.View)]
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

    [HasPermission(Permissions.Attendance.Mark)]
    public async Task<IActionResult> History(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var end = to ?? today;
        var start = from ?? end.AddDays(-30);
        if (currentUser.EmployeeId is not { } me)
        {
            TempData["Error"] = "Your account is not linked to an employee profile.";
            return RedirectToAction("Index", "Home");
        }

        var result = await attendance.GetEmployeeAttendanceAsync(me, start, end, ct);
        if (result.IsFailure)
        {
            TempData["Error"] = result.Error.Message;
            return RedirectToAction("Index", "Home");
        }

        ViewBag.From = start;
        ViewBag.To = end;
        ViewBag.IsSelf = true;
        return View("Employee", result.Value);
    }

    /// <summary>A manager's view of one employee's attendance (scope-checked and audited in the service).</summary>
    public async Task<IActionResult> Employee(int id, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var end = to ?? today;
        var start = from ?? end.AddDays(-30);
        var result = await attendance.GetEmployeeAttendanceAsync(id, start, end, ct);
        if (result.IsFailure)
        {
            return result.Error.ToStatusCode() == StatusCodes.Status403Forbidden ? Forbid() : NotFound();
        }

        ViewBag.From = start;
        ViewBag.To = end;
        ViewBag.IsSelf = currentUser.EmployeeId == id;
        return View(result.Value);
    }
}
