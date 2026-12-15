using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Communication;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace IIPL.Web.Controllers;

[Authorize]
public sealed class TeamsController(
    ICurrentUser currentUser,
    UserContext userCtx,
    IOptions<TeamsOptions> options) : Controller
{
    [HasPermission(Permissions.Teams.Access)]
    public async Task<IActionResult> Index()
    {
        ViewBag.MyEmployeeId = currentUser.EmployeeId;
        ViewBag.CanSend = await userCtx.CanAsync(Permissions.Teams.SendMessages);
        ViewBag.CanCreateGroups = await userCtx.CanAsync(Permissions.Teams.CreateGroupChats);
        ViewBag.CanManageGroups = await userCtx.CanAsync(Permissions.Teams.ManageGroupMembers);
        ViewBag.CanShareFiles = await userCtx.CanAsync(Permissions.Teams.ShareFiles);
        ViewBag.CanDownloadFiles = await userCtx.CanAsync(Permissions.Teams.DownloadSharedFiles);
        ViewBag.CanSearch = await userCtx.CanAsync(Permissions.Teams.SearchMessages);
        ViewBag.MaxFileBytes = options.Value.MaxFileSizeBytes;
        ViewBag.AllowedExtensions = string.Join(", ", options.Value.AllowedExtensions);
        return View();
    }

    public IActionResult Policy()
    {
        ViewBag.RetentionDays = options.Value.DefaultRetentionDays;
        return View();
    }
}
