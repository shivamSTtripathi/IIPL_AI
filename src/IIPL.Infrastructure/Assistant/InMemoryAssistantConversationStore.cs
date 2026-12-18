using System.Globalization;
using IIPL.Application.Assistant;
using Microsoft.Extensions.Caching.Memory;

namespace IIPL.Infrastructure.Assistant;

/// <summary>
/// Ephemeral per-user conversation store for active chat context (Step 3).
/// Step 6 extends persistence to SQL Server with retention policies.
/// </summary>
public sealed class InMemoryAssistantConversationStore(IMemoryCache cache) : IAssistantConversationStore
{
    private static readonly TimeSpan SlidingTtl = TimeSpan.FromHours(8);

    public Task<IReadOnlyList<AssistantTurnDto>> GetTurnsAsync(int userId, string conversationId, CancellationToken cancellationToken = default)
    {
        var key = TurnsKey(userId, conversationId);
        if (cache.TryGetValue(key, out List<AssistantTurnDto>? turns) && turns is not null)
        {
            lock (turns)
            {
                return Task.FromResult<IReadOnlyList<AssistantTurnDto>>([.. turns]);
            }
        }

        return Task.FromResult<IReadOnlyList<AssistantTurnDto>>([]);
    }

    public Task<string?> GetLatestConversationIdAsync(int userId, CancellationToken cancellationToken = default)
    {
        cache.TryGetValue(LatestKey(userId), out string? convId);
        return Task.FromResult(convId);
    }

    public Task SaveTurnAsync(int userId, string conversationId, AssistantTurnDto userTurn, AssistantTurnDto assistantTurn, int maxTurns,
        CancellationToken cancellationToken = default)
    {
        var key = TurnsKey(userId, conversationId);
        var list = cache.GetOrCreate(key, entry =>
        {
            entry.SlidingExpiration = SlidingTtl;
            return new List<AssistantTurnDto>();
        })!;

        var maxMessages = Math.Clamp(maxTurns, 2, 20) * 2;
        lock (list)
        {
            list.Add(userTurn);
            list.Add(assistantTurn);
            if (list.Count > maxMessages)
            {
                list.RemoveRange(0, list.Count - maxMessages);
            }
        }

        cache.Set(LatestKey(userId), conversationId, new MemoryCacheEntryOptions { SlidingExpiration = SlidingTtl });
        return Task.CompletedTask;
    }

    public Task ClearAsync(int userId, string? conversationId, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            cache.Remove(TurnsKey(userId, conversationId));
        }

        if (cache.TryGetValue(LatestKey(userId), out string? latest) && latest is not null)
        {
            if (string.IsNullOrWhiteSpace(conversationId) || string.Equals(latest, conversationId, StringComparison.Ordinal))
            {
                cache.Remove(TurnsKey(userId, latest));
                cache.Remove(LatestKey(userId));
            }
        }

        return Task.CompletedTask;
    }

    private static string TurnsKey(int userId, string conversationId) =>
        string.Create(CultureInfo.InvariantCulture, $"ia:turns:{userId}:{conversationId}");

    private static string LatestKey(int userId) =>
        string.Create(CultureInfo.InvariantCulture, $"ia:latest:{userId}");
}
