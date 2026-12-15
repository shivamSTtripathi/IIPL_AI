using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>Tracks live online/offline presence and active SignalR connection count per employee.</summary>
public sealed class ChatUserPresence : Entity<int>
{
    private ChatUserPresence() { }

    public ChatUserPresence(int employeeId)
    {
        if (employeeId <= 0)
        {
            throw new DomainException("Employee is required.");
        }

        EmployeeId = employeeId;
        Status = PresenceStatus.Offline;
    }

    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public PresenceStatus Status { get; private set; }
    public int ActiveConnectionCount { get; private set; }
    public DateTime LastSeenAtUtc { get; private set; }

    public void Connect(DateTime nowUtc)
    {
        ActiveConnectionCount = Math.Max(0, ActiveConnectionCount) + 1;
        Status = PresenceStatus.Online;
        LastSeenAtUtc = nowUtc;
    }

    public void Disconnect(DateTime nowUtc)
    {
        ActiveConnectionCount = Math.Max(0, ActiveConnectionCount - 1);
        Status = ActiveConnectionCount > 0 ? PresenceStatus.Online : PresenceStatus.Offline;
        LastSeenAtUtc = nowUtc;
    }

    public void SetManualStatus(PresenceStatus status, DateTime nowUtc)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainException("Unknown presence status.");
        }

        Status = ActiveConnectionCount > 0 ? status : PresenceStatus.Offline;
        LastSeenAtUtc = nowUtc;
    }
}
