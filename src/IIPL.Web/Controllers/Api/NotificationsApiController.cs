using IIPL.Application.Notifications;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

/// <summary>The signed-in user's in-app notifications for the bell (cookie auth + antiforgery header on POST).</summary>
[ApiController]
[Authorize]
[Route("web-api/notifications")]
public sealed class NotificationsApiController(INotificationService notifications) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int take = 10, bool unreadOnly = false, CancellationToken ct = default) =>
        Ok(await notifications.ListMineAsync(Math.Clamp(take, 1, 50), unreadOnly, ct));

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) => Ok(await notifications.UnreadCountAsync(ct));

    [HttpPost("{id:long}/read")]
    public async Task<IActionResult> MarkRead(long id, CancellationToken ct) => this.ToActionResult(await notifications.MarkReadAsync(id, ct));

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct) => this.ToActionResult(await notifications.MarkAllReadAsync(ct));
}
