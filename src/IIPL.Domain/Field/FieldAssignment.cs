using IIPL.Domain.Attendance;
using IIPL.Domain.Common;

namespace IIPL.Domain.Field;

/// <summary>A field task or customer/audit visit assigned by a manager to an employee.</summary>
public sealed class FieldAssignment : AuditableEntity
{
    public const int DefaultRadiusMeters = 150;

    /// <summary>
    /// When the destination has coordinates, a field punch (check-in or check-out) is accepted only within this
    /// distance of it. Anywhere further away the punch is refused.
    /// </summary>
    public const int PunchRadiusMeters = 150;

    private FieldAssignment() { }

    public FieldAssignment(int assigneeEmployeeId, int assignedByEmployeeId, string destinationName, string? destinationAddress,
        GeoPoint? destination, int radiusMeters, string purpose, DateOnly expectedDate, TimeOnly? expectedStartTime, TimeOnly? expectedEndTime)
    {
        if (expectedStartTime.HasValue && expectedEndTime.HasValue && expectedEndTime <= expectedStartTime)
        {
            throw new DomainException("Expected end time must be after the expected start time.");
        }

        if (radiusMeters is < 20 or > 5000)
        {
            throw new DomainException("Destination radius must be between 20 and 5000 metres.");
        }

        AssigneeEmployeeId = assigneeEmployeeId;
        AssignedByEmployeeId = assignedByEmployeeId;
        DestinationName = Guard.Required(destinationName, nameof(DestinationName), 150);
        DestinationAddress = Guard.Optional(destinationAddress, nameof(DestinationAddress), 300);
        DestinationLatitude = destination?.Latitude;
        DestinationLongitude = destination?.Longitude;
        RadiusMeters = radiusMeters;
        Purpose = Guard.Required(purpose, nameof(Purpose), 500);
        ExpectedDate = expectedDate;
        ExpectedStartTime = expectedStartTime;
        ExpectedEndTime = expectedEndTime;
        Status = FieldAssignmentStatus.Assigned;
    }

    public int AssigneeEmployeeId { get; private set; }
    public int AssignedByEmployeeId { get; private set; }
    public string DestinationName { get; private set; } = string.Empty;
    public string? DestinationAddress { get; private set; }
    public decimal? DestinationLatitude { get; private set; }
    public decimal? DestinationLongitude { get; private set; }
    public int RadiusMeters { get; private set; }
    public string Purpose { get; private set; } = string.Empty;
    public DateOnly ExpectedDate { get; private set; }
    public TimeOnly? ExpectedStartTime { get; private set; }
    public TimeOnly? ExpectedEndTime { get; private set; }
    public FieldAssignmentStatus Status { get; private set; }
    public string? ResponseReason { get; private set; }
    public DateTime? RespondedAtUtc { get; private set; }

    public GeoPoint? Destination => DestinationLatitude.HasValue && DestinationLongitude.HasValue
        ? new GeoPoint(DestinationLatitude.Value, DestinationLongitude.Value)
        : null;

    public void Accept(DateTime nowUtc)
    {
        EnsureStatus(FieldAssignmentStatus.Assigned);
        Status = FieldAssignmentStatus.Accepted;
        RespondedAtUtc = nowUtc;
    }

    public void Decline(string reason, DateTime nowUtc)
    {
        EnsureStatus(FieldAssignmentStatus.Assigned);
        ResponseReason = Guard.Required(reason, "Reason", 300);
        Status = FieldAssignmentStatus.Declined;
        RespondedAtUtc = nowUtc;
    }

    public void Cancel(string? reason)
    {
        if (Status is not (FieldAssignmentStatus.Assigned or FieldAssignmentStatus.Accepted))
        {
            throw new DomainException("Only assignments that have not started can be cancelled.");
        }

        ResponseReason = Guard.Optional(reason, "Reason", 300);
        Status = FieldAssignmentStatus.Cancelled;
    }

    public void Start()
    {
        EnsureStatus(FieldAssignmentStatus.Accepted);
        Status = FieldAssignmentStatus.InProgress;
    }

    public void Complete()
    {
        EnsureStatus(FieldAssignmentStatus.InProgress);
        Status = FieldAssignmentStatus.Completed;
    }

    public void Review(bool approved)
    {
        EnsureStatus(FieldAssignmentStatus.Completed);
        Status = approved ? FieldAssignmentStatus.Approved : FieldAssignmentStatus.Rejected;
    }

    public void MarkMissed()
    {
        if (Status is FieldAssignmentStatus.Assigned or FieldAssignmentStatus.Accepted)
        {
            Status = FieldAssignmentStatus.Missed;
        }
    }

    /// <summary>Evaluates a position against the destination, if the destination has coordinates.</summary>
    public GeofenceAssessment AssessPosition(GeoPoint? position, decimal? accuracyMeters, int maxAccuracyMeters)
    {
        if (Destination is null)
        {
            return position is null
                ? new GeofenceAssessment(GeofenceStatus.Unknown, null, VerificationStatus.Unverified, RiskFlags.NoLocation)
                : GeofenceAssessment.NotApplicable;
        }

        var assessment = GeofenceEvaluator.Evaluate(position, accuracyMeters, Destination.Value, RadiusMeters, maxAccuracyMeters);
        // Outside the assignment radius the punch is flagged. Punches beyond PunchRadiusMeters are refused by the
        // field and attendance services before this assessment is recorded.
        return assessment.Status == GeofenceStatus.Outside
            ? assessment with { Flags = (assessment.Flags & ~RiskFlags.OutsideGeofence) | RiskFlags.AwayFromDestination }
            : assessment;
    }

    /// <summary>Distance in metres from <paramref name="position"/> to the destination; null when the destination has no coordinates.</summary>
    public decimal? DistanceFromDestination(GeoPoint position) =>
        Destination is { } destination ? Math.Round((decimal)GeoCalculator.DistanceMeters(position, destination), 2) : null;

    /// <summary>True when a punch at <paramref name="position"/> is allowed by the <see cref="PunchRadiusMeters"/> rule.</summary>
    public bool IsWithinPunchRadius(GeoPoint? position) =>
        Destination is null || (position is { } p && DistanceFromDestination(p) <= PunchRadiusMeters);

    private void EnsureStatus(FieldAssignmentStatus expected)
    {
        if (Status != expected)
        {
            throw new DomainException($"Assignment must be '{expected}' for this action but is '{Status}'.");
        }
    }
}
