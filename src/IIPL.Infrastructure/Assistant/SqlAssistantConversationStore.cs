using System.Globalization;
using IIPL.Application.Assistant;
using IIPL.Domain.Assistant;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Assistant;

/// <summary>
/// SQL Server-backed per-user conversation store with a short-TTL memory cache,
/// per-conversation turn limits, strict UserId ownership isolation, and retention expiry.
/// </summary>
public sealed class SqlAssistantConversationStore(
    AppDbContext db,
    IMemoryCache cache,
    TimeProvider clock,
    IOptions<IntelliAssistOptions> options) : IAssistantConversationStore
{
    private static readonly TimeSpan HotCacheTtl = TimeSpan.FromMinutes(20);

    private sealed record CachedTurns(DateTime ExpiresAtUtc, List<AssistantTurnDto> Turns);

    public async Task<IReadOnlyList<AssistantTurnDto>> GetTurnsAsync(int userId, string conversationId, CancellationToken cancellationToken = default)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(conversationId))
        {
            return [];
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var key = TurnsKey(userId, conversationId);
        if (cache.TryGetValue(key, out CachedTurns? cached) && cached is not null && cached.ExpiresAtUtc > nowUtc)
        {
            return [.. cached.Turns];
        }

        var conv = await db.AssistantConversations
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.ConversationKey == conversationId && c.ExpiresAtUtc > nowUtc)
            .Select(c => new { c.Id, c.ExpiresAtUtc })
            .FirstOrDefaultAsync(cancellationToken);

        if (conv is null)
        {
            cache.Remove(key);
            return [];
        }

        var msgs = await db.AssistantMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conv.Id && m.UserId == userId)
            .OrderBy(m => m.Id)
            .Select(m => new { m.Role, m.Content, m.SentAtUtc })
            .ToListAsync(cancellationToken);

        var turns = msgs
            .Select(m => new AssistantTurnDto(
                m.Role,
                m.Content,
                m.SentAtUtc,
                IndiaTime.Format(m.SentAtUtc, "hh:mm tt") + " IST"))
            .ToList();

        cache.Set(key, new CachedTurns(conv.ExpiresAtUtc, turns), HotCacheTtl);
        return turns;
    }

    public async Task<string?> GetLatestConversationIdAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
        {
            return null;
        }

        var latestKey = LatestKey(userId);
        if (cache.TryGetValue(latestKey, out string? cachedId) && !string.IsNullOrWhiteSpace(cachedId))
        {
            return cachedId;
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var convKey = await db.AssistantConversations
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.ExpiresAtUtc > nowUtc)
            .OrderByDescending(c => c.LastActivityUtc)
            .Select(c => c.ConversationKey)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(convKey))
        {
            cache.Set(latestKey, convKey, HotCacheTtl);
        }

        return convKey;
    }

    public async Task SaveTurnAsync(int userId, string conversationId, AssistantTurnDto userTurn, AssistantTurnDto assistantTurn, int maxTurns,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(conversationId))
        {
            return;
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var retentionDays = Math.Clamp(options.Value.RetentionDays, 1, 90);
        var expiresAtUtc = nowUtc.AddDays(retentionDays);
        var maxMessages = Math.Clamp(maxTurns, 2, 20) * 2;

        await db.ExecuteInTransactionAsync(async ct =>
        {
            var conv = await db.AssistantConversations
                .FirstOrDefaultAsync(c => c.UserId == userId && c.ConversationKey == conversationId, ct);

            if (conv is not null && conv.ExpiresAtUtc <= nowUtc)
            {
                await db.AssistantMessages
                    .Where(m => m.ConversationId == conv.Id && m.UserId == userId)
                    .ExecuteDeleteAsync(ct);
                db.AssistantConversations.Remove(conv);
                await db.SaveChangesAsync(ct);
                conv = null;
            }

            if (conv is null)
            {
                conv = AssistantConversation.Create(userId, conversationId, userTurn.Content, nowUtc, expiresAtUtc);
                db.AssistantConversations.Add(conv);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                conv.Touch(nowUtc, expiresAtUtc, userTurn.Content);
            }

            db.AssistantMessages.Add(AssistantMessage.Create(conv.Id, userId, userTurn.Role, userTurn.Content, userTurn.TimestampUtc));
            db.AssistantMessages.Add(AssistantMessage.Create(conv.Id, userId, assistantTurn.Role, assistantTurn.Content, assistantTurn.TimestampUtc));
            await db.SaveChangesAsync(ct);

            var allIds = await db.AssistantMessages
                .AsNoTracking()
                .Where(m => m.ConversationId == conv.Id && m.UserId == userId)
                .OrderByDescending(m => m.Id)
                .Select(m => m.Id)
                .ToListAsync(ct);

            if (allIds.Count > maxMessages)
            {
                var idsToDelete = allIds.Skip(maxMessages).ToList();
                await db.AssistantMessages
                    .Where(m => m.UserId == userId && idsToDelete.Contains(m.Id))
                    .ExecuteDeleteAsync(ct);
            }

            return true;
        }, cancellationToken);

        cache.Remove(TurnsKey(userId, conversationId));
        cache.Set(LatestKey(userId), conversationId, HotCacheTtl);
    }

    public async Task ClearAsync(int userId, string? conversationId, CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
        {
            return;
        }

        List<string> clearedKeys = [];
        await db.ExecuteInTransactionAsync(async ct =>
        {
            var query = db.AssistantConversations.Where(c => c.UserId == userId);
            if (!string.IsNullOrWhiteSpace(conversationId))
            {
                query = query.Where(c => c.ConversationKey == conversationId);
            }

            var convs = await query.ToListAsync(ct);
            if (convs.Count == 0)
            {
                return false;
            }

            var convIds = convs.Select(c => c.Id).ToList();
            clearedKeys = convs.Select(c => c.ConversationKey).ToList();

            await db.AssistantMessages
                .Where(m => m.UserId == userId && convIds.Contains(m.ConversationId))
                .ExecuteDeleteAsync(ct);

            db.AssistantConversations.RemoveRange(convs);
            await db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);

        foreach (var k in clearedKeys)
        {
            cache.Remove(TurnsKey(userId, k));
        }

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            cache.Remove(TurnsKey(userId, conversationId));
        }

        if (cache.TryGetValue(LatestKey(userId), out string? latest) && latest is not null
            && (string.IsNullOrWhiteSpace(conversationId) || string.Equals(latest, conversationId, StringComparison.Ordinal)))
        {
            cache.Remove(LatestKey(userId));
        }
    }

    /// <summary>Deletes conversations and messages that have passed their retention window or were previously cleared.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var softDeleteCutoff = nowUtc.AddDays(-7);

        return await db.ExecuteInTransactionAsync(async ct =>
        {
            var expiredConvIds = await db.AssistantConversations
                .IgnoreQueryFilters()
                .Where(c => c.ExpiresAtUtc <= nowUtc || (c.IsDeleted && (c.DeletedAtUtc == null || c.DeletedAtUtc <= softDeleteCutoff)))
                .Select(c => c.Id)
                .ToListAsync(ct);

            if (expiredConvIds.Count == 0)
            {
                return 0;
            }

            await db.AssistantMessages
                .Where(m => expiredConvIds.Contains(m.ConversationId))
                .ExecuteDeleteAsync(ct);

            return await db.AssistantConversations
                .IgnoreQueryFilters()
                .Where(c => expiredConvIds.Contains(c.Id))
                .ExecuteDeleteAsync(ct);
        }, cancellationToken);
    }

    private static string TurnsKey(int userId, string conversationId) =>
        string.Create(CultureInfo.InvariantCulture, $"ia:turns:{userId}:{conversationId}");

    private static string LatestKey(int userId) =>
        string.Create(CultureInfo.InvariantCulture, $"ia:latest:{userId}");
}
