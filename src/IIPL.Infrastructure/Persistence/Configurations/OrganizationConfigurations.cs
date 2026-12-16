using IIPL.Domain.Organization;
using IIPL.Domain.Scheduling;
using IIPL.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.ToTable("Branches", Schemas.Organization);
        b.ConfigureAuditable();
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Address).HasMaxLength(300);
        b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> b)
    {
        b.ToTable("Departments", Schemas.Organization);
        b.ConfigureAuditable();
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(300);
        b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.HeadEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DesignationConfiguration : IEntityTypeConfiguration<Designation>
{
    public void Configure(EntityTypeBuilder<Designation> b)
    {
        b.ToTable("Designations", Schemas.Organization);
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(300);
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class OfficeLocationConfiguration : IEntityTypeConfiguration<OfficeLocation>
{
    public void Configure(EntityTypeBuilder<OfficeLocation> b)
    {
        b.ToTable("OfficeLocations", Schemas.Organization, t =>
        {
            t.HasCheckConstraint("CK_OfficeLocations_Latitude", "[Latitude] BETWEEN -90 AND 90");
            t.HasCheckConstraint("CK_OfficeLocations_Longitude", "[Longitude] BETWEEN -180 AND 180");
            t.HasCheckConstraint("CK_OfficeLocations_Radius", $"[RadiusMeters] BETWEEN {OfficeLocation.MinRadiusMeters} AND {OfficeLocation.MaxRadiusMeters}");
        });
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Address).HasMaxLength(300);
        b.Property(x => x.Latitude).Coordinate();
        b.Property(x => x.Longitude).Coordinate();
        b.Ignore(x => x.Centre);
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.ToTable("Employees", Schemas.Organization);
        b.ConfigureAuditable();
        b.Property(x => x.EmployeeCode).HasMaxLength(20);
        b.Property(x => x.FirstName).HasMaxLength(60);
        b.Property(x => x.LastName).HasMaxLength(60);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.Mobile).HasMaxLength(20);
        b.Property(x => x.EmergencyContact).HasMaxLength(150);
        b.Property(x => x.EmploymentType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Ignore(x => x.FullName);
        b.Ignore(x => x.CanMarkAttendance);

        b.HasIndex(x => x.EmployeeCode).IsUnique();
        b.HasIndex(x => x.Email).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.UserId).IsUnique().HasFilter("[UserId] IS NOT NULL");
        b.HasIndex(x => new { x.DepartmentId, x.Status });
        b.HasIndex(x => x.ManagerId);

        // Leave module: private date of birth, plus persisted month/day columns so the birthday calendar never needs the year.
        b.ToTable(t => t.HasCheckConstraint("CK_Employees_DateOfBirth", "[DateOfBirth] IS NULL OR [DateOfBirth] < [DateOfJoining]"));
        b.Property<int?>("BirthMonth").HasComputedColumnSql("DATEPART(month, [DateOfBirth])", stored: true);
        b.Property<int?>("BirthDay").HasComputedColumnSql("DATEPART(day, [DateOfBirth])", stored: true);
        b.HasIndex("BirthMonth", "BirthDay").HasDatabaseName("IX_Employees_Birthday");

        b.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Designation).WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.OfficeLocation).WithMany().HasForeignKey(x => x.OfficeLocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AttendancePolicy>().WithMany().HasForeignKey(x => x.AttendancePolicyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithOne().HasForeignKey<Employee>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> b)
    {
        b.ToTable("Shifts", Schemas.Scheduling, t =>
        {
            t.HasCheckConstraint("CK_Shifts_Times", "[EndTime] > [StartTime]");
            t.HasCheckConstraint("CK_Shifts_Grace", "[GraceMinutes] BETWEEN 0 AND 120");
        });
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.WeeklyOffDays).HasConversion<int>();
        b.Ignore(x => x.SpanMinutes);
        b.Ignore(x => x.ScheduledWorkMinutes);
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class AttendancePolicyConfiguration : IEntityTypeConfiguration<AttendancePolicy>
{
    public void Configure(EntityTypeBuilder<AttendancePolicy> b)
    {
        b.ToTable("AttendancePolicies", Schemas.Scheduling);
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.OutsideGeofenceAction).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}
