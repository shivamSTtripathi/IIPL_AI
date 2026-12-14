using IIPL.Domain.Attendance;
using IIPL.Domain.Audit;
using IIPL.Domain.Field;
using IIPL.Domain.Organization;
using IIPL.Domain.Privacy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

internal sealed class AttendanceEventConfiguration : IEntityTypeConfiguration<AttendanceEvent>
{
    public void Configure(EntityTypeBuilder<AttendanceEvent> b)
    {
        b.ToTable("AttendanceEvents", Schemas.Attendance);
        b.Property(x => x.EventType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.GeofenceStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.VerificationStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.RiskFlags).HasConversion<int>();
        b.Property(x => x.Latitude).Coordinate();
        b.Property(x => x.Longitude).Coordinate();
        b.Property(x => x.AccuracyMeters).Meters();
        b.Property(x => x.DistanceMeters).Meters();
        b.Property(x => x.DeviceRefHash).HasMaxLength(64).IsFixedLength();
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.Property(x => x.UserAgent).HasMaxLength(512);
        b.Property(x => x.IdempotencyKey).HasMaxLength(64);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.CreatedBy).HasMaxLength(256);
        b.Ignore(x => x.Location);

        b.HasIndex(x => new { x.EmployeeId, x.AttendanceDate, x.OccurredAtUtc });
        b.HasIndex(x => x.AttendanceDate);
        b.HasIndex(x => new { x.EmployeeId, x.IdempotencyKey }).IsUnique().HasFilter("[IdempotencyKey] IS NOT NULL");

        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<OfficeLocation>().WithMany().HasForeignKey(x => x.OfficeLocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FieldVisit>().WithMany().HasForeignKey(x => x.FieldVisitId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> b)
    {
        b.ToTable("AttendanceRecords", Schemas.Attendance, t =>
            t.HasCheckConstraint("CK_AttendanceRecords_Minutes", "[WorkedMinutes] >= 0 AND [BreakMinutes] >= 0 AND [LateMinutes] >= 0 AND [EarlyLeaveMinutes] >= 0 AND [OvertimeMinutes] >= 0"));
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.PrimaryMethod).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.CreatedBy).HasMaxLength(256);
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Ignore(x => x.IsCheckedIn);

        b.HasIndex(x => new { x.EmployeeId, x.AttendanceDate }).IsUnique();
        b.HasIndex(x => new { x.AttendanceDate, x.Status });
        // Database-level guarantee of at most one open session per employee (duplicate check-in protection).
        b.HasIndex(x => x.EmployeeId).IsUnique().HasFilter("[OpenSessionStartUtc] IS NOT NULL AND [IsClosed] = 0")
            .HasDatabaseName("UX_AttendanceRecords_OneOpenSession");

        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FieldAssignmentConfiguration : IEntityTypeConfiguration<FieldAssignment>
{
    public void Configure(EntityTypeBuilder<FieldAssignment> b)
    {
        b.ToTable("FieldAssignments", Schemas.Field);
        b.ConfigureAuditable();
        b.Property(x => x.DestinationName).HasMaxLength(150);
        b.Property(x => x.DestinationAddress).HasMaxLength(300);
        b.Property(x => x.DestinationLatitude).Coordinate();
        b.Property(x => x.DestinationLongitude).Coordinate();
        b.Property(x => x.Purpose).HasMaxLength(500);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ResponseReason).HasMaxLength(300);
        b.Ignore(x => x.Destination);

        b.HasIndex(x => new { x.AssigneeEmployeeId, x.ExpectedDate });
        b.HasIndex(x => new { x.ExpectedDate, x.Status });

        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.AssigneeEmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.AssignedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FieldVisitConfiguration : IEntityTypeConfiguration<FieldVisit>
{
    public void Configure(EntityTypeBuilder<FieldVisit> b)
    {
        b.ToTable("FieldVisits", Schemas.Field);
        b.Property(x => x.CheckInLatitude).Coordinate();
        b.Property(x => x.CheckInLongitude).Coordinate();
        b.Property(x => x.CheckOutLatitude).Coordinate();
        b.Property(x => x.CheckOutLongitude).Coordinate();
        b.Property(x => x.CheckInAccuracyMeters).Meters();
        b.Property(x => x.CheckOutAccuracyMeters).Meters();
        b.Property(x => x.CheckInDistanceMeters).Meters();
        b.Property(x => x.CheckInRiskFlags).HasConversion<int>();
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.ReviewStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ReviewComment).HasMaxLength(500);
        b.Property(x => x.CreatedBy).HasMaxLength(256);
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Ignore(x => x.IsOpen);

        b.HasIndex(x => x.FieldAssignmentId);
        b.HasIndex(x => x.EmployeeId).IsUnique().HasFilter("[CheckOutUtc] IS NULL").HasDatabaseName("UX_FieldVisits_OneOpenVisit");

        b.HasOne(x => x.FieldAssignment).WithMany().HasForeignKey(x => x.FieldAssignmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.ReviewedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("AuditLogs", Schemas.Audit);
        b.Property(x => x.UserName).HasMaxLength(256);
        b.Property(x => x.Action).HasMaxLength(100);
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.EntityId).HasMaxLength(50);
        b.Property(x => x.OldValues).HasMaxLength(-1);
        b.Property(x => x.NewValues).HasMaxLength(-1);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.Property(x => x.UserAgent).HasMaxLength(512);
        b.Property(x => x.CorrelationId).HasMaxLength(64);
        b.HasIndex(x => x.OccurredAtUtc);
        b.HasIndex(x => new { x.Action, x.OccurredAtUtc });
        b.HasIndex(x => new { x.EntityType, x.EntityId });
    }
}

internal sealed class LocationConsentConfiguration : IEntityTypeConfiguration<LocationConsent>
{
    public void Configure(EntityTypeBuilder<LocationConsent> b)
    {
        b.ToTable("LocationConsents", Schemas.Audit);
        b.Property(x => x.NoticeVersion).HasMaxLength(20);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.HasIndex(x => new { x.EmployeeId, x.NoticeVersion }).IsUnique();
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
