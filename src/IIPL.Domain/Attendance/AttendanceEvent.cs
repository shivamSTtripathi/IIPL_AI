using IIPL.Domain.Common;

namespace IIPL.Domain.Attendance;

/// <summary>
/// Immutable record of a single attendance action. Events are never updated or deleted; corrections
/// are added as new events so the original history is always preserved.
/// </summary>
public sealed class AttendanceEvent : Entity<long>
{
    private AttendanceEvent() { }

    private AttendanceEvent(int employeeId, DateOnly attendanceDate, AttendanceEventType eventType, AttendanceMethod method, DateTime occurredAtUtc)
    {
        EmployeeId = employeeId;
        AttendanceDate = attendanceDate;
        EventType = eventType;
        Method = method;
        OccurredAtUtc = DateTime.SpecifyKind(occurredAtUtc, DateTimeKind.Utc);
        CreatedAtUtc = OccurredAtUtc;
    }

    public int EmployeeId { get; private set; }
    public DateOnly AttendanceDate { get; private set; }
    public AttendanceEventType EventType { get; private set; }
    public AttendanceMethod Method { get; private set; }

    /// <summary>Authoritative server time (UTC).</summary>
    public DateTime OccurredAtUtc { get; private set; }

    /// <summary>Time reported by the device. Diagnostic only, never used for calculations.</summary>
    public DateTime? ClientTimeUtc { get; private set; }

    public decimal? Latitude { get; private set; }
    public decimal? Longitude { get; private set; }
    public decimal? AccuracyMeters { get; private set; }
    public decimal? DistanceMeters { get; private set; }
    public GeofenceStatus GeofenceStatus { get; private set; }
    public int? OfficeLocationId { get; private set; }
    public long? FieldVisitId { get; private set; }
    public VerificationStatus VerificationStatus { get; private set; }
    public RiskFlags RiskFlags { get; private set; }

    /// <summary>SHA-256 hash of a random per-browser identifier; not a hardware identifier.</summary>
    public string? DeviceRefHash { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public string? CreatedBy { get; private set; }

    public GeoPoint? Location => Latitude.HasValue && Longitude.HasValue ? new GeoPoint(Latitude.Value, Longitude.Value) : null;

    public static AttendanceEvent Create(
        int employeeId,
        DateOnly attendanceDate,
        AttendanceEventType eventType,
        AttendanceMethod method,
        DateTime occurredAtUtc,
        DateTime? clientTimeUtc,
        GeoPoint? location,
        decimal? accuracyMeters,
        GeofenceAssessment assessment,
        int? officeLocationId,
        DeviceContext device,
        string? idempotencyKey,
        string? createdBy,
        long? fieldVisitId = null,
        string? notes = null)
    {
        return new AttendanceEvent(employeeId, attendanceDate, eventType, method, occurredAtUtc)
        {
            ClientTimeUtc = clientTimeUtc.HasValue ? DateTime.SpecifyKind(clientTimeUtc.Value, DateTimeKind.Utc) : null,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            AccuracyMeters = accuracyMeters.HasValue ? Math.Round(accuracyMeters.Value, 2) : null,
            DistanceMeters = assessment.DistanceMeters.HasValue ? Math.Round(assessment.DistanceMeters.Value, 2) : null,
            GeofenceStatus = assessment.Status,
            VerificationStatus = assessment.Verification,
            RiskFlags = assessment.Flags,
            OfficeLocationId = officeLocationId,
            FieldVisitId = fieldVisitId,
            DeviceRefHash = device.DeviceRefHash,
            IpAddress = device.IpAddress,
            UserAgent = device.UserAgent is { Length: > 512 } ua ? ua[..512] : device.UserAgent,
            IdempotencyKey = idempotencyKey,
            CreatedBy = createdBy,
            Notes = notes,
        };
    }

    public void AddRiskFlags(RiskFlags flags) => RiskFlags |= flags;
}

/// <summary>Request metadata captured with every event.</summary>
public sealed record DeviceContext(string? DeviceRefHash, string? IpAddress, string? UserAgent);
