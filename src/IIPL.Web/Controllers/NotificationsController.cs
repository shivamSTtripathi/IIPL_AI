using IIPL.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>All of the signed-in user's notifications (the bell shows only the latest).</summary>
[Authorize]
public sealed class NotificationsController(INotificationService notifications) : Controller
{
    public async Task<IActionResult> Index(bool unread = false, CancellationToken ct = default)
    {
        ViewBag.UnreadOnly = unread;
        return View(await notifications.ListMineAsync(100, unread, ct));
    }

    [HttpPost]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(ct);
        TempData["Success"] = "All notifications marked as read.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Marks one notification read and follows its link (only links inside this site).</summary>
    [HttpPost]
    public async Task<IActionResult> Open(long id, string? link, CancellationToken ct)
    {
        await notifications.MarkReadAsync(id, ct);
        return !string.IsNullOrEmpty(link) && Url.IsLocalUrl(link) ? LocalRedirect(link) : RedirectToAction(nameof(Index));
    }
}
