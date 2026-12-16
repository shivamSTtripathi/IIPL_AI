using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Domain.Organization;
using IIPL.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

// Leave, holiday & birthday management (schema "leave"). Foreign keys to existing tables use Restrict, like the rest of the model:
// employees and users are never hard-deleted, so leave history is never orphaned.

internal static class LeaveColumns
{
    /// <summary>Day quantities: whole or half days up to 9999.5.</summary>
    public static PropertyBuilder<decimal> Days(this PropertyBuilder<decimal> p) => p.HasPrecision(5, 1);
}

/// <summary>Name of the SQL sequence that numbers leave applications.</summary>
public static class LeaveSequences
{
    public const string ApplicationNumbers = "LeaveApplicationNumbers";
}

internal sealed class LeaveTypeConfiguration : IEntityTypeConfiguration<LeaveType>
{
    public void Configure(EntityTypeBuilder<LeaveType> b)
    {
        b.ToTable("LeaveTypes", Schemas.Leave, t =>
        {
            t.HasCheckConstraint("CK_LeaveTypes_Days", "[MaxBackdatedDays] BETWEEN 0 AND 365 AND [MinNoticeDays] BETWEEN 0 AND 365");
            t.HasCheckConstraint("CK_LeaveTypes_PaidTracksBalance", "[IsPaid] = 0 OR [TracksBalance] = 1");
        });
        b.ConfigureAuditable();
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(300);
        b.Property(x => x.ColorHex).HasMaxLength(7).IsUnicode(false);
        b.Ignore(x => x.Rules);
        b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class LeavePolicyConfiguration : IEntityTypeConfiguration<LeavePolicy>
{
    public void Configure(EntityTypeBuilder<LeavePolicy> b)
    {
        b.ToTable("LeavePolicies", Schemas.Leave);
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(300);
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.IsDefault).IsUnique().HasFilter("[IsDefault] = 1 AND [IsDeleted] = 0").HasDatabaseName("UX_LeavePolicies_SingleDefault");
    }
}

internal sealed class LeavePolicyEntitlementConfiguration : IEntityTypeConfiguration<LeavePolicyEntitlement>
{
    public void Configure(EntityTypeBuilder<LeavePolicyEntitlement> b)
    {
        b.ToTable("LeavePolicyEntitlements", Schemas.Leave, t =>
            t.HasCheckConstraint("CK_LeavePolicyEntitlements_Days", "[AnnualDays] BETWEEN 0 AND 365 AND [MaxCarryForwardDays] BETWEEN 0 AND 365"));
        b.ConfigureAuditable();
        b.Property(x => x.AnnualDays).Days();
        b.Property(x => x.MaxCarryForwardDays).Days();
        b.Property(x => x.AccrualMethod).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => new { x.LeavePolicyId, x.LeaveTypeId }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasOne<LeavePolicy>().WithMany().HasForeignKey(x => x.LeavePolicyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EmployeeLeavePolicyConfiguration : IEntityTypeConfiguration<EmployeeLeavePolicy>
{
    public void Configure(EntityTypeBuilder<EmployeeLeavePolicy> b)
    {
        b.ToTable("EmployeeLeavePolicies", Schemas.Leave, t =>
            t.HasCheckConstraint("CK_EmployeeLeavePolicies_Range", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]"));
        b.ConfigureAuditable();
        b.HasIndex(x => new { x.EmployeeId, x.EffectiveFrom });
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LeavePolicy>().WithMany().HasForeignKey(x => x.LeavePolicyId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LeaveBalanceConfiguration : IEntityTypeConfiguration<LeaveBalance>
{
    public void Configure(EntityTypeBuilder<LeaveBalance> b)
    {
        b.ToTable("LeaveBalances", Schemas.Leave, t =>
            t.HasCheckConstraint("CK_LeaveBalances_NonNegative", "[Allocated] >= 0 AND [CarriedForward] >= 0 AND [Used] >= 0 AND [Pending] >= 0"));
        b.Property(x => x.Allocated).Days();
        b.Property(x => x.CarriedForward).Days();
        b.Property(x => x.Adjusted).Days();
        b.Property(x => x.Used).Days();
        b.Property(x => x.Pending).Days();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Ignore(x => x.TotalCredited);
        b.Ignore(x => x.Remaining);
        b.HasIndex(x => new { x.EmployeeId, x.LeaveTypeId, x.Year }).IsUnique();
        b.HasIndex(x => new { x.Year, x.LeaveTypeId });
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LeaveBalanceTransactionConfiguration : IEntityTypeConfiguration<LeaveBalanceTransaction>
{
    public void Configure(EntityTypeBuilder<LeaveBalanceTransaction> b)
    {
        b.ToTable("LeaveBalanceTransactions", Schemas.Leave, t => t.HasCheckConstraint("CK_LeaveBalanceTransactions_Days", "[Days] > 0"));
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Days).Days();
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.HasIndex(x => new { x.LeaveBalanceId, x.OccurredAtUtc });
        b.HasIndex(x => new { x.EmployeeId, x.Year });

        // One ledger row of each kind per application: an application can never be reserved, deducted or restored twice.
        b.HasIndex(x => new { x.LeaveApplicationId, x.Type }).IsUnique().HasFilter("[LeaveApplicationId] IS NOT NULL")
            .HasDatabaseName("UX_LeaveBalanceTransactions_ApplicationType");
        b.HasOne(x => x.Balance).WithMany().HasForeignKey(x => x.LeaveBalanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LeaveApplication>().WithMany().HasForeignKey(x => x.LeaveApplicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.PerformedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LeaveApplicationConfiguration : IEntityTypeConfiguration<LeaveApplication>
{
    public void Configure(EntityTypeBuilder<LeaveApplication> b)
    {
        b.ToTable("LeaveApplications", Schemas.Leave, t =>
        {
            t.HasCheckConstraint("CK_LeaveApplications_Range", "[EndDate] >= [StartDate]");
            t.HasCheckConstraint("CK_LeaveApplications_Days", "[ChargeableDays] > 0 AND [CalendarDays] >= 1");
        });
        b.ConfigureAuditable();
        b.Property(x => x.ApplicationNumber).HasMaxLength(30).IsUnicode(false);
        b.Property(x => x.StartSession).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.EndSession).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.RouteTier).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ChargeableDays).Days();
        b.Property(x => x.Reason).HasMaxLength(LeaveApplication.ReasonMaxLength);
        b.Property(x => x.EmergencyContact).HasMaxLength(150);
        b.Property(x => x.AdditionalRemarks).HasMaxLength(LeaveApplication.RemarksMaxLength);
        b.Property(x => x.DecisionRemarks).HasMaxLength(LeaveApplication.RemarksMaxLength);
        b.Property(x => x.CancellationReason).HasMaxLength(LeaveApplication.RemarksMaxLength);
        b.Ignore(x => x.Year);

        b.HasIndex(x => x.ApplicationNumber).IsUnique();
        b.HasIndex(x => new { x.Status, x.RouteTier });
        b.HasIndex(x => new { x.EmployeeId, x.StartDate });
        b.HasIndex(x => new { x.StartDate, x.EndDate });

        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ApplicantUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Days).WithOne(d => d.Application).HasForeignKey(d => d.LeaveApplicationId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Days).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class LeaveApplicationDayConfiguration : IEntityTypeConfiguration<LeaveApplicationDay>
{
    public void Configure(EntityTypeBuilder<LeaveApplicationDay> b)
    {
        b.ToTable("LeaveApplicationDays", Schemas.Leave);
        b.Property(x => x.Half).HasConversion<string>().HasMaxLength(12);
        b.Property(x => x.NonChargeableReason).HasConversion<string>().HasMaxLength(12);

        // The database refuses two active (pending/approved) applications covering the same half-day of one employee.
        b.HasIndex(x => new { x.EmployeeId, x.Date, x.Half }).IsUnique().HasFilter("[IsActive] = 1").HasDatabaseName("UX_LeaveApplicationDays_ActiveSlot");
        b.HasIndex(x => new { x.Date, x.IsActive });
        b.HasIndex(x => x.LeaveApplicationId);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LeaveApprovalActionConfiguration : IEntityTypeConfiguration<LeaveApprovalAction>
{
    public void Configure(EntityTypeBuilder<LeaveApprovalAction> b)
    {
        b.ToTable("LeaveApprovalActions", Schemas.Leave);
        b.Property(x => x.Action).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ActorName).HasMaxLength(150);
        b.Property(x => x.Remarks).HasMaxLength(LeaveApplication.RemarksMaxLength);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.HasIndex(x => new { x.LeaveApplicationId, x.OccurredAtUtc });
        b.HasOne<LeaveApplication>().WithMany().HasForeignKey(x => x.LeaveApplicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LeaveAttachmentConfiguration : IEntityTypeConfiguration<LeaveAttachment>
{
    public void Configure(EntityTypeBuilder<LeaveAttachment> b)
    {
        b.ToTable("LeaveAttachments", Schemas.Leave);
        b.ConfigureAuditable();
        b.Property(x => x.OriginalFileName).HasMaxLength(255);
        b.Property(x => x.StorageKey).HasMaxLength(200).IsUnicode(false);
        b.Property(x => x.ContentType).HasMaxLength(100).IsUnicode(false);
        b.Property(x => x.Sha256).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        b.HasIndex(x => x.StorageKey).IsUnique();
        b.HasIndex(x => x.LeaveApplicationId);
        b.HasOne<LeaveApplication>().WithMany().HasForeignKey(x => x.LeaveApplicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HolidayConfiguration : IEntityTypeConfiguration<Holiday>
{
    public void Configure(EntityTypeBuilder<Holiday> b)
    {
        b.ToTable("Holidays", Schemas.Leave, t => t.HasCheckConstraint("CK_Holidays_Year", "[Year] = YEAR([Date])"));
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(300);
        b.Property(x => x.Category).HasConversion<string>().HasMaxLength(20);
        b.Ignore(x => x.IsCompanyWide);
        b.Ignore(x => x.DayOfWeek);
        b.HasIndex(x => new { x.Date, x.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.Year);
        b.HasMany(x => x.Scopes).WithOne(s => s.Holiday).HasForeignKey(s => s.HolidayId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Scopes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class HolidayScopeConfiguration : IEntityTypeConfiguration<HolidayScope>
{
    public void Configure(EntityTypeBuilder<HolidayScope> b)
    {
        b.ToTable("HolidayScopes", Schemas.Leave, t =>
            t.HasCheckConstraint("CK_HolidayScopes_Target", "[BranchId] IS NOT NULL OR [DepartmentId] IS NOT NULL"));
        b.HasIndex(x => x.HolidayId);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LeaveSettingsConfiguration : IEntityTypeConfiguration<LeaveSettings>
{
    public void Configure(EntityTypeBuilder<LeaveSettings> b)
    {
        b.ToTable("LeaveSettings", Schemas.Leave, t =>
        {
            t.HasCheckConstraint("CK_LeaveSettings_Singleton", $"[Id] = {LeaveSettings.SingletonId}");
            t.HasCheckConstraint("CK_LeaveSettings_Attachment", $"[MaxAttachmentSizeMb] BETWEEN 1 AND {LeaveSettings.MaxAttachmentSizeLimitMb}");
        });
        b.ConfigureAuditable();
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.OrganizationWeeklyOffDays).HasConversion<int>();
        b.Property(x => x.AllowedAttachmentExtensions).HasMaxLength(200).IsUnicode(false);
        b.Property(x => x.ApplicationNumberPrefix).HasMaxLength(8).IsUnicode(false);
        b.Ignore(x => x.AttachmentExtensions);
    }
}

internal sealed class BirthdayGreetingConfiguration : IEntityTypeConfiguration<BirthdayGreeting>
{
    public void Configure(EntityTypeBuilder<BirthdayGreeting> b)
    {
        b.ToTable("BirthdayGreetings", Schemas.Leave);
        b.HasIndex(x => new { x.EmployeeId, x.Year }).IsUnique();
        b.HasIndex(x => x.CelebrationDate);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("Notifications", Schemas.Notifications);
        b.Property(x => x.Category).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Title).HasMaxLength(150);
        b.Property(x => x.Body).HasMaxLength(500);
        b.Property(x => x.LinkUrl).HasMaxLength(300);
        b.Property(x => x.DedupeKey).HasMaxLength(150).IsUnicode(false);
        b.Ignore(x => x.IsBroadcast);
        b.HasIndex(x => x.DedupeKey).IsUnique();
        b.HasIndex(x => new { x.RecipientUserId, x.CreatedAtUtc });
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RecipientUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NotificationReadConfiguration : IEntityTypeConfiguration<NotificationRead>
{
    public void Configure(EntityTypeBuilder<NotificationRead> b)
    {
        b.ToTable("NotificationReads", Schemas.Notifications);
        b.HasKey(x => new { x.NotificationId, x.UserId });
        b.HasOne<Notification>().WithMany().HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
