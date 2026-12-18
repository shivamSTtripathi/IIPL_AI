using IIPL.Domain.Assistant;
using IIPL.Domain.Attendance;
using IIPL.Domain.Audit;
using IIPL.Domain.Communication;
using IIPL.Domain.Field;
using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Domain.Organization;
using IIPL.Domain.Privacy;
using IIPL.Domain.Projects;
using IIPL.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Abstractions;

/// <summary>
/// Unit of work over the application's tables. EF Core's DbSet already implements the repository pattern,
/// so no extra repository layer is added.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<Branch> Branches { get; }
    DbSet<Department> Departments { get; }
    DbSet<Designation> Designations { get; }
    DbSet<Employee> Employees { get; }
    DbSet<OfficeLocation> OfficeLocations { get; }
    DbSet<Shift> Shifts { get; }
    DbSet<AttendancePolicy> AttendancePolicies { get; }
    DbSet<AttendanceEvent> AttendanceEvents { get; }
    DbSet<AttendanceRecord> AttendanceRecords { get; }
    DbSet<FieldAssignment> FieldAssignments { get; }
    DbSet<FieldVisit> FieldVisits { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<LocationConsent> LocationConsents { get; }

    // Phase 2: projects, modules, tasks, work updates and dependencies (schema "proj").
    DbSet<Project> Projects { get; }
    DbSet<ProjectMember> ProjectMembers { get; }
    DbSet<ProjectModule> ProjectModules { get; }
    DbSet<ModuleMember> ModuleMembers { get; }
    DbSet<ProjectTask> ProjectTasks { get; }
    DbSet<TaskAssignment> TaskAssignments { get; }
    DbSet<ModuleDependency> ModuleDependencies { get; }
    DbSet<TaskDependency> TaskDependencies { get; }
    DbSet<EmployeeWorkUpdate> EmployeeWorkUpdates { get; }
    DbSet<ProjectActivity> ProjectActivities { get; }

    // Phase 3: IIPL Teams internal communication & monitoring (schema "comm").
    DbSet<ChatConversation> ChatConversations { get; }
    DbSet<ChatConversationMember> ChatConversationMembers { get; }
    DbSet<ChatMessage> ChatMessages { get; }
    DbSet<ChatMessageAttachment> ChatMessageAttachments { get; }
    DbSet<ChatMessageReaction> ChatMessageReactions { get; }
    DbSet<ChatMessageReadReceipt> ChatMessageReadReceipts { get; }
    DbSet<ChatGroupSettings> ChatGroupSettings { get; }
    DbSet<ChatUserPresence> ChatUserPresences { get; }
    DbSet<ChatMessageReport> ChatMessageReports { get; }
    DbSet<CommunicationAuditLog> CommunicationAuditLogs { get; }

    // Leave, holiday & birthday management (schema "leave") and in-app notifications (schema "notify").
    DbSet<LeaveType> LeaveTypes { get; }
    DbSet<LeavePolicy> LeavePolicies { get; }
    DbSet<LeavePolicyEntitlement> LeavePolicyEntitlements { get; }
    DbSet<EmployeeLeavePolicy> EmployeeLeavePolicies { get; }
    DbSet<LeaveBalance> LeaveBalances { get; }
    DbSet<LeaveBalanceTransaction> LeaveBalanceTransactions { get; }
    DbSet<LeaveApplication> LeaveApplications { get; }
    DbSet<LeaveApplicationDay> LeaveApplicationDays { get; }
    DbSet<LeaveApprovalAction> LeaveApprovalActions { get; }
    DbSet<LeaveAttachment> LeaveAttachments { get; }
    DbSet<Holiday> Holidays { get; }
    DbSet<HolidayScope> HolidayScopes { get; }
    DbSet<LeaveSettings> LeaveSettings { get; }
    DbSet<BirthdayGreeting> BirthdayGreetings { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<NotificationRead> NotificationReads { get; }

    // IIPL IntelliAssist conversation persistence (schema "assist").
    DbSet<AssistantConversation> AssistantConversations { get; }
    DbSet<AssistantMessage> AssistantMessages { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> in one database transaction (with the provider's retry strategy).</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default);
}
