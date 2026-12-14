using IIPL.Domain.Common;

namespace IIPL.Domain.Privacy;

/// <summary>Record that an employee acknowledged a specific version of the location privacy notice.</summary>
public sealed class LocationConsent : Entity<int>
{
    public const string CurrentNoticeVersion = "2026-12-v1";

    private LocationConsent() { }

    public LocationConsent(int employeeId, string noticeVersion, DateTime acknowledgedAtUtc, string? ipAddress)
    {
        EmployeeId = employeeId;
        NoticeVersion = noticeVersion;
        AcknowledgedAtUtc = acknowledgedAtUtc;
        IpAddress = ipAddress;
    }

    public int EmployeeId { get; private set; }
    public string NoticeVersion { get; private set; } = string.Empty;
    public DateTime AcknowledgedAtUtc { get; private set; }
    public string? IpAddress { get; private set; }
}
