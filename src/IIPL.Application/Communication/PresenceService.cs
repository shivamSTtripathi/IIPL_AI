using IIPL.Application.Abstractions;
using IIPL.Domain.Communication;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Communication;

public interface IPresenceService
{
    Task<PresenceStatus> ConnectAsync(int employeeId, CancellationToken cancellationToken = default);
    Task<PresenceStatus> DisconnectAsync(int employeeId, CancellationToken cancellationToken = default);
}

public sealed class PresenceService(
    IApplicationDbContext db,
    IChatRealtimePublisher realtime,
    TimeProvider clock) : IPresenceService
{
    public async Task<PresenceStatus> ConnectAsync(int employeeId, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.ChatUserPresences.FirstOrDefaultAsync(p => p.EmployeeId == employeeId, cancellationToken);
        if (row is null)
        {
            row = new ChatUserPresence(employeeId);
            row.Connect(now);
            db.ChatUserPresences.Add(row);
        }
        else
        {
            row.Connect(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await realtime.PublishPresenceChangedAsync(employeeId, row.Status, row.LastSeenAtUtc, cancellationToken);
        return row.Status;
    }

    public async Task<PresenceStatus> DisconnectAsync(int employeeId, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.ChatUserPresences.FirstOrDefaultAsync(p => p.EmployeeId == employeeId, cancellationToken);
        if (row is null)
        {
            return PresenceStatus.Offline;
        }

        row.Disconnect(now);
        await db.SaveChangesAsync(cancellationToken);
        await realtime.PublishPresenceChangedAsync(employeeId, row.Status, row.LastSeenAtUtc, cancellationToken);
        return row.Status;
    }
}
