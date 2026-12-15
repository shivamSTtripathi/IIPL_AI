using IIPL.Domain.Attendance;
using IIPL.Domain.Audit;
using IIPL.Domain.Field;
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

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs <paramref name="action"/> in one database transaction (with the provider's retry strategy).</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default);
}
