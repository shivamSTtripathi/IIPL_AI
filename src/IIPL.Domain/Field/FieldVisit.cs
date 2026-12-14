using IIPL.Domain.Common;

namespace IIPL.Domain.Field;

public enum VisitReviewStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>The actual visit carried out for a <see cref="FieldAssignment"/>: check-in/out positions and times.</summary>
public sealed class FieldVisit : Entity<long>, IAuditable
{
    private FieldVisit() { }

    public FieldVisit(int fieldAssignmentId, int employeeId, DateTime checkInUtc, GeoPoint? position, decimal? accuracyMeters, decimal? distanceMeters, Attendance.RiskFlags riskFlags)
    {
        FieldAssignmentId = fieldAssignmentId;
        EmployeeId = employeeId;
        CheckInUtc = checkInUtc;
        CheckInLatitude = position?.Latitude;
        CheckInLongitude = position?.Longitude;
        CheckInAccuracyMeters = accuracyMeters;
        CheckInDistanceMeters = distanceMeters;
        CheckInRiskFlags = riskFlags;
        ReviewStatus = VisitReviewStatus.Pending;
    }

    public int FieldAssignmentId { get; private set; }
    public FieldAssignment? FieldAssignment { get; private set; }
    public int EmployeeId { get; private set; }
    public DateTime CheckInUtc { get; private set; }
    public decimal? CheckInLatitude { get; private set; }
    public decimal? CheckInLongitude { get; private set; }
    public decimal? CheckInAccuracyMeters { get; private set; }
    public decimal? CheckInDistanceMeters { get; private set; }
    public Attendance.RiskFlags CheckInRiskFlags { get; private set; }
    public DateTime? CheckOutUtc { get; private set; }
    public decimal? CheckOutLatitude { get; private set; }
    public decimal? CheckOutLongitude { get; private set; }
    public decimal? CheckOutAccuracyMeters { get; private set; }
    public int? DurationMinutes { get; private set; }
    public string? Notes { get; private set; }
    public VisitReviewStatus ReviewStatus { get; private set; }
    public string? ReviewComment { get; private set; }
    public int? ReviewedByEmployeeId { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }

    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsOpen => CheckOutUtc is null;

    public void CheckOut(DateTime checkOutUtc, GeoPoint? position, decimal? accuracyMeters, string? notes)
    {
        if (!IsOpen)
        {
            throw new DomainException("This visit has already been checked out.");
        }

        if (checkOutUtc < CheckInUtc)
        {
            throw new DomainException("Check-out cannot be before check-in.");
        }

        CheckOutUtc = checkOutUtc;
        CheckOutLatitude = position?.Latitude;
        CheckOutLongitude = position?.Longitude;
        CheckOutAccuracyMeters = accuracyMeters;
        DurationMinutes = (int)Math.Floor((checkOutUtc - CheckInUtc).TotalMinutes);
        Notes = Guard.Optional(notes, nameof(Notes), 1000);
    }

    public void Review(bool approved, string? comment, int reviewerEmployeeId, DateTime nowUtc)
    {
        if (IsOpen)
        {
            throw new DomainException("A visit can only be reviewed after check-out.");
        }

        if (ReviewStatus != VisitReviewStatus.Pending)
        {
            throw new DomainException("This visit has already been reviewed.");
        }

        ReviewStatus = approved ? VisitReviewStatus.Approved : VisitReviewStatus.Rejected;
        ReviewComment = Guard.Optional(comment, nameof(ReviewComment), 500);
        ReviewedByEmployeeId = reviewerEmployeeId;
        ReviewedAtUtc = nowUtc;
    }
}
