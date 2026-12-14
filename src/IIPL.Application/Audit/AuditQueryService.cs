using IIPL.Application.Abstractions;
using IIPL.Shared.Paging;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Audit;

public sealed record AuditLogDto(long Id, DateTime OccurredAtUtc, string? UserName, string Action, string? EntityType, string? EntityId,
    string? OldValues, string? NewValues, string? IpAddress);

public sealed record AuditFilter(string? Action, string? UserName, DateOnly? From, DateOnly? To, int Page = 1, int PageSize = 50);

public interface IAuditQueryService
{
    Task<PagedResult<AuditLogDto>> ListAsync(AuditFilter filter, CancellationToken cancellationToken = default);
}

public sealed class AuditQueryService(IApplicationDbContext db) : IAuditQueryService
{
    public async Task<PagedResult<AuditLogDto>> ListAsync(AuditFilter filter, CancellationToken cancellationToken = default)
    {
        var query = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            query = query.Where(a => a.Action.StartsWith(filter.Action.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(filter.UserName))
        {
            query = query.Where(a => a.UserName != null && a.UserName.Contains(filter.UserName.Trim()));
        }

        if (filter.From is { } from)
        {
            var start = Shared.Time.IndiaTime.DayRangeUtc(from).StartUtc;
            query = query.Where(a => a.OccurredAtUtc >= start);
        }

        if (filter.To is { } to)
        {
            var end = Shared.Time.IndiaTime.DayRangeUtc(to).EndUtc;
            query = query.Where(a => a.OccurredAtUtc < end);
        }

        var page = new PageRequest(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(a => a.Id).Skip(page.Skip).Take(page.SafePageSize)
            .Select(a => new AuditLogDto(a.Id, a.OccurredAtUtc, a.UserName, a.Action, a.EntityType, a.EntityId, a.OldValues, a.NewValues, a.IpAddress))
            .ToListAsync(cancellationToken);
        return new PagedResult<AuditLogDto>(items, page.SafePage, page.SafePageSize, total);
    }
}
