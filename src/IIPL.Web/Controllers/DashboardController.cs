using IIPL.Application.Authorization;
using IIPL.Application.Organization;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

public sealed class DashboardController(IOrganizationService organization) : Controller
{
    /// <summary>Personal dashboard: punch in/out, today's status, calendar, field visits.</summary>
    [HasPermission(Permissions.Attendance.Mark)]
    public IActionResult Me() => View();

    /// <summary>MD / manager dashboard. Data is limited to the viewer's scope by the services.</summary>
    [HasPermission(Permissions.Dashboard.ViewManagement)]
    public async Task<IActionResult> Management(CancellationToken ct)
    {
        ViewBag.Departments = (await organization.ListDepartmentsAsync(ct)).Where(d => d.IsActive).ToList();
        return View();
    }
}
