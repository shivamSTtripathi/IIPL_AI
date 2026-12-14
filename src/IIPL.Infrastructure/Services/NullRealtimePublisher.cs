using IIPL.Application.Abstractions;

namespace IIPL.Infrastructure.Services;

/// <summary>Used by hosts without a SignalR hub (e.g. the REST API).</summary>
public sealed class NullRealtimePublisher : IRealtimePublisher
{
    public Task PublishAttendanceChangedAsync(AttendanceChangedMessage message, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
