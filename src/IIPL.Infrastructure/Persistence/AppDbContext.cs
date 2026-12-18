using System.Linq.Expressions;
using IIPL.Application.Abstractions;
using IIPL.Domain.Assistant;
using IIPL.Domain.Attendance;
using IIPL.Domain.Audit;
using IIPL.Domain.Common;
using IIPL.Domain.Communication;
using IIPL.Domain.Field;
using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Domain.Organization;
using IIPL.Domain.Privacy;
using IIPL.Domain.Projects;
using IIPL.Domain.Scheduling;
using IIPL.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>(options), IApplicationDbContext
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Designation> Designations => Set<Designation>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<OfficeLocation> OfficeLocations => Set<OfficeLocation>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<AttendancePolicy> AttendancePolicies => Set<AttendancePolicy>();
    public DbSet<AttendanceEvent> AttendanceEvents => Set<AttendanceEvent>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<FieldAssignment> FieldAssignments => Set<FieldAssignment>();
    public DbSet<FieldVisit> FieldVisits => Set<FieldVisit>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<LocationConsent> LocationConsents => Set<LocationConsent>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    // Phase 2: projects, modules, tasks, work updates and dependencies (schema "proj").
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<ProjectModule> ProjectModules => Set<ProjectModule>();
    public DbSet<ModuleMember> ModuleMembers => Set<ModuleMember>();
    public DbSet<ProjectTask> ProjectTasks => Set<ProjectTask>();
    public DbSet<TaskAssignment> TaskAssignments => Set<TaskAssignment>();
    public DbSet<ModuleDependency> ModuleDependencies => Set<ModuleDependency>();
    public DbSet<TaskDependency> TaskDependencies => Set<TaskDependency>();
    public DbSet<EmployeeWorkUpdate> EmployeeWorkUpdates => Set<EmployeeWorkUpdate>();
    public DbSet<ProjectActivity> ProjectActivities => Set<ProjectActivity>();

    // Phase 3: IIPL Teams internal communication & monitoring (schema "comm").
    public DbSet<ChatConversation> ChatConversations => Set<ChatConversation>();
    public DbSet<ChatConversationMember> ChatConversationMembers => Set<ChatConversationMember>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<ChatMessageAttachment> ChatMessageAttachments => Set<ChatMessageAttachment>();
    public DbSet<ChatMessageReaction> ChatMessageReactions => Set<ChatMessageReaction>();
    public DbSet<ChatMessageReadReceipt> ChatMessageReadReceipts => Set<ChatMessageReadReceipt>();
    public DbSet<ChatGroupSettings> ChatGroupSettings => Set<ChatGroupSettings>();
    public DbSet<ChatUserPresence> ChatUserPresences => Set<ChatUserPresence>();
    public DbSet<ChatMessageReport> ChatMessageReports => Set<ChatMessageReport>();
    public DbSet<CommunicationAuditLog> CommunicationAuditLogs => Set<CommunicationAuditLog>();

    // Leave, holiday & birthday management (schema "leave") and in-app notifications (schema "notify").
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeavePolicy> LeavePolicies => Set<LeavePolicy>();
    public DbSet<LeavePolicyEntitlement> LeavePolicyEntitlements => Set<LeavePolicyEntitlement>();
    public DbSet<EmployeeLeavePolicy> EmployeeLeavePolicies => Set<EmployeeLeavePolicy>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<LeaveBalanceTransaction> LeaveBalanceTransactions => Set<LeaveBalanceTransaction>();
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<LeaveApplicationDay> LeaveApplicationDays => Set<LeaveApplicationDay>();
    public DbSet<LeaveApprovalAction> LeaveApprovalActions => Set<LeaveApprovalAction>();
    public DbSet<LeaveAttachment> LeaveAttachments => Set<LeaveAttachment>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<HolidayScope> HolidayScopes => Set<HolidayScope>();
    public DbSet<LeaveSettings> LeaveSettings => Set<LeaveSettings>();
    public DbSet<BirthdayGreeting> BirthdayGreetings => Set<BirthdayGreeting>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRead> NotificationReads => Set<NotificationRead>();

    // IIPL IntelliAssist conversation persistence (schema "assist").
    public DbSet<AssistantConversation> AssistantConversations => Set<AssistantConversation>();
    public DbSet<AssistantMessage> AssistantMessages => Set<AssistantMessage>();

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
    {
        var strategy = Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var transaction = await Database.BeginTransactionAsync(ct);
            var result = await action(ct);
            await transaction.CommitAsync(ct);
            return result;
        }, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        ConfigureIdentity(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Leave application numbers (LV-2026-000001) come from a sequence, so concurrent submissions never get the same number.
        builder.HasSequence<long>(Configurations.LeaveSequences.ApplicationNumbers, Schemas.Leave).StartsAt(1).IncrementsBy(1);

        // Soft-deleted rows are hidden everywhere unless IgnoreQueryFilters() is used.
        foreach (var entityType in builder.Model.GetEntityTypes().Where(t => typeof(ISoftDeletable).IsAssignableFrom(t.ClrType)))
        {
            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var body = Expression.Equal(Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted)), Expression.Constant(false));
            builder.Entity(entityType.ClrType).HasQueryFilter(Expression.Lambda(body, parameter));
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HavePrecision(3);
        configurationBuilder.Properties<string>().HaveMaxLength(256);
    }

    private static void ConfigureIdentity(ModelBuilder builder)
    {
        const string schema = Schemas.Identity;
        builder.Entity<ApplicationUser>(b =>
        {
            b.ToTable("Users", schema);
            b.Property(u => u.DisplayName).HasMaxLength(150);
            b.Property(u => u.PasswordHash).HasMaxLength(512);
            b.Property(u => u.SecurityStamp).HasMaxLength(128);
            b.Property(u => u.ConcurrencyStamp).HasMaxLength(128);
            b.Property(u => u.PhoneNumber).HasMaxLength(20);
        });
        builder.Entity<ApplicationRole>(b =>
        {
            b.ToTable("Roles", schema);
            b.Property(r => r.Description).HasMaxLength(300);
            b.Property(r => r.ConcurrencyStamp).HasMaxLength(128);
        });
        builder.Entity<IdentityUserRole<int>>().ToTable("UserRoles", schema);
        builder.Entity<IdentityUserClaim<int>>(b =>
        {
            b.ToTable("UserClaims", schema);
            b.Property(c => c.ClaimValue).HasMaxLength(1024);
        });
        builder.Entity<IdentityUserLogin<int>>().ToTable("UserLogins", schema);
        builder.Entity<IdentityRoleClaim<int>>(b =>
        {
            b.ToTable("RoleClaims", schema);
            b.Property(c => c.ClaimValue).HasMaxLength(1024);
        });
        builder.Entity<IdentityUserToken<int>>(b =>
        {
            b.ToTable("UserTokens", schema);
            b.Property(t => t.Value).HasMaxLength(1024);
        });

        builder.Entity<Permission>(b =>
        {
            b.ToTable("Permissions", schema);
            b.Property(p => p.Name).HasMaxLength(100);
            b.Property(p => p.Group).HasMaxLength(50);
            b.Property(p => p.Description).HasMaxLength(300);
            b.HasIndex(p => p.Name).IsUnique();
        });
        builder.Entity<RolePermission>(b =>
        {
            b.ToTable("RolePermissions", schema);
            b.HasKey(rp => new { rp.RoleId, rp.PermissionId });
            b.HasOne<ApplicationRole>().WithMany().HasForeignKey(rp => rp.RoleId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(rp => rp.Permission).WithMany().HasForeignKey(rp => rp.PermissionId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<RefreshToken>(b =>
        {
            b.ToTable("RefreshTokens", schema);
            b.Property(t => t.TokenHash).HasMaxLength(64).IsFixedLength();
            b.Property(t => t.RevokedReason).HasMaxLength(100);
            b.Property(t => t.CreatedByIp).HasMaxLength(64);
            b.HasIndex(t => t.TokenHash).IsUnique();
            b.HasIndex(t => new { t.UserId, t.FamilyId });
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public static class Schemas
{
    public const string Identity = "identity";
    public const string Organization = "org";
    public const string Scheduling = "sched";
    public const string Attendance = "att";
    public const string Field = "field";
    public const string Audit = "audit";
    public const string Projects = "proj";
    public const string Communication = "comm";
    public const string Leave = "leave";
    public const string Notifications = "notify";
    public const string Assistant = "assist";
}
