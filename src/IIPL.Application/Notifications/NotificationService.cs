using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Leave;
using IIPL.Domain.Notifications;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Notifications;

/// <summary>A notification to create. Body text must never contain confidential details (leave reasons, medical documents).</summary>
public sealed record NotificationRequest(int? RecipientUserId, NotificationCategory Category, string Title, string Body, string? LinkUrl, string DedupeKey,
    DateTime? ExpiresAtUtc = null);

public interface INotificationService
{
    /// <summary>
    /// Adds notifications to the current unit of work (saved with the caller's SaveChanges). Requests whose dedupe key already exists are
    /// skipped; the unique index on DedupeKey is the final guard.
    /// </summary>
    Task EnqueueAsync(IReadOnlyCollection<NotificationRequest> requests, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationDto>> ListMineAsync(int take = 20, bool unreadOnly = false, CancellationToken cancellationToken = default);
    Task<int> UnreadCountAsync(CancellationToken cancellationToken = default);
    Task<Result> MarkReadAsync(long id, CancellationToken cancellationToken = default);
    Task<Result> MarkAllReadAsync(CancellationToken cancellationToken = default);
}

/// <summary>In-app notifications (no notification system existed before the leave module). Email can be added behind this later.</summary>
public sealed class NotificationService(IApplicationDbContext db, LeaveAccess access) : INotificationService
{
    public async Task EnqueueAsync(IReadOnlyCollection<NotificationRequest> requests, CancellationToken cancellationToken = default)
    {
        if (requests.Count == 0)
        {
            return;
        }

        var keys = requests.Select(r => r.DedupeKey).Distinct().ToList();
        var existing = await db.Notifications.AsNoTracking().Where(n => keys.Contains(n.DedupeKey)).Select(n => n.DedupeKey).ToListAsync(cancellationToken);
        var seen = new HashSet<string>(existing, StringComparer.Ordinal);
        var now = access.NowUtc;
        foreach (var r in requests.Where(r => seen.Add(r.DedupeKey)))
        {
            db.Notifications.Add(new Notification(r.RecipientUserId, r.Category, r.Title, r.Body, r.LinkUrl, r.DedupeKey, now, r.ExpiresAtUtc));
        }
    }

    public async Task<IReadOnlyList<NotificationDto>> ListMineAsync(int take = 20, bool unreadOnly = false, CancellationToken cancellationToken = default)
    {
        if (access.UserId is not { } me)
        {
            return [];
        }

        var query = Visible(me);
        if (unreadOnly)
        {
            query = query.Where(n => !db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == me));
        }

        return await query.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id).Take(Math.Clamp(take, 1, 100))
            .Select(n => new NotificationDto(n.Id, n.Category, n.Title, n.Body, n.LinkUrl, n.CreatedAtUtc,
                db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == me)))
            .ToListAsync(cancellationToken);
    }

    public async Task<int> UnreadCountAsync(CancellationToken cancellationToken = default) =>
        access.UserId is { } me
            ? await Visible(me).CountAsync(n => !db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == me), cancellationToken)
            : 0;

    public async Task<Result> MarkReadAsync(long id, CancellationToken cancellationToken = default)
    {
        if (access.UserId is not { } me)
        {
            return CommonErrors.NotAuthenticated;
        }

        if (!await Visible(me).AnyAsync(n => n.Id == id, cancellationToken))
        {
            return CommonErrors.NotFound(nameof(Notification), id);
        }

        if (!await db.NotificationReads.AnyAsync(r => r.NotificationId == id && r.UserId == me, cancellationToken))
        {
            db.NotificationReads.Add(new NotificationRead(id, me, access.NowUtc));
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result> MarkAllReadAsync(CancellationToken cancellationToken = default)
    {
        if (access.UserId is not { } me)
        {
            return CommonErrors.NotAuthenticated;
        }

        var unread = await Visible(me).Where(n => !db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == me))
            .Select(n => n.Id).ToListAsync(cancellationToken);
        var now = access.NowUtc;
        foreach (var id in unread)
        {
            db.NotificationReads.Add(new NotificationRead(id, me, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private IQueryable<Notification> Visible(int userId)
    {
        var now = access.NowUtc;
        return db.Notifications.AsNoTracking()
            .Where(n => (n.RecipientUserId == userId || n.RecipientUserId == null) && (n.ExpiresAtUtc == null || n.ExpiresAtUtc > now));
    }
}
