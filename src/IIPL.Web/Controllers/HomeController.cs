using System.Diagnostics;
using IIPL.Application.Authorization;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

public sealed class HomeController(UserContext userContext) : Controller
{
    /// <summary>Sends managers to the management dashboard and everyone else to their personal dashboard.</summary>
    public async Task<IActionResult> Index()
    {
        if (await userContext.CanAsync(Permissions.Dashboard.ViewManagement) && !userContext.HasEmployeeProfile)
        {
            return RedirectToAction("Management", "Dashboard");
        }

        return userContext.HasEmployeeProfile
            ? RedirectToAction("Me", "Dashboard")
            : RedirectToAction("Management", "Dashboard");
    }

    [AllowAnonymous]
    public IActionResult PrivacyNotice() => View();

    [AllowAnonymous, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}
