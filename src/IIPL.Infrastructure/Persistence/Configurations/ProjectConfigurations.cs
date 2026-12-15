using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

// Phase 2: project, module, task, workload and dependency tables (schema "proj").
// Every foreign key is Restrict (NO ACTION): nothing cascades into existing or new data; rows are soft-deleted or released.

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> b)
    {
        b.ToTable("Projects", Schemas.Projects, t =>
        {
            t.HasCheckConstraint("CK_Projects_Dates", "[ExpectedEndDate] IS NULL OR [StartDate] IS NULL OR [ExpectedEndDate] >= [StartDate]");
            t.HasCheckConstraint("CK_Projects_NextTaskNumber", "[NextTaskNumber] >= 1");
        });
        b.ConfigureAuditable();
        b.Property(x => x.Code).HasMaxLength(Project.CodeMaxLength);
        b.Property(x => x.Name).HasMaxLength(Project.NameMaxLength);
        b.Property(x => x.Description).HasMaxLength(Project.TextMaxLength);
        b.Property(x => x.Objectives).HasMaxLength(Project.TextMaxLength);
        b.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Ignore(x => x.IsClosed);

        b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => new { x.Status, x.IsArchived });
        b.HasIndex(x => x.ProjectManagerEmployeeId);
        b.HasIndex(x => x.DepartmentId);

        b.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ProjectManager).WithMany().HasForeignKey(x => x.ProjectManagerEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> b)
    {
        b.ToTable("ProjectMembers", Schemas.Projects, t =>
            t.HasCheckConstraint("CK_ProjectMembers_Dates", "[ReleasedOn] IS NULL OR [ReleasedOn] >= [AssignedOn]"));
        b.ConfigureAuditable();
        b.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Responsibility).HasMaxLength(ProjectMember.ResponsibilityMaxLength);
        b.Property(x => x.ReleaseReason).HasMaxLength(300);
        b.Ignore(x => x.IsCurrent);

        // One current assignment per employee and project; released rows stay as history.
        b.HasIndex(x => new { x.ProjectId, x.EmployeeId }).IsUnique()
            .HasFilter("[ReleasedOn] IS NULL AND [IsDeleted] = 0").HasDatabaseName("UX_ProjectMembers_Current");
        b.HasIndex(x => new { x.EmployeeId, x.ReleasedOn });

        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProjectModuleConfiguration : IEntityTypeConfiguration<ProjectModule>
{
    public void Configure(EntityTypeBuilder<ProjectModule> b)
    {
        b.ToTable("ProjectModules", Schemas.Projects, t =>
            t.HasCheckConstraint("CK_ProjectModules_Dates", "[DueDate] IS NULL OR [StartDate] IS NULL OR [DueDate] >= [StartDate]"));
        b.ConfigureAuditable();
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.Responsibilities).HasMaxLength(1000);
        b.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

        b.HasIndex(x => new { x.ProjectId, x.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => new { x.ProjectId, x.Status });

        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ModuleMemberConfiguration : IEntityTypeConfiguration<ModuleMember>
{
    public void Configure(EntityTypeBuilder<ModuleMember> b)
    {
        b.ToTable("ModuleMembers", Schemas.Projects, t =>
            t.HasCheckConstraint("CK_ModuleMembers_Dates", "[ReleasedOn] IS NULL OR [ReleasedOn] >= [AssignedOn]"));
        b.ConfigureAuditable();
        b.Property(x => x.Responsibility).HasMaxLength(500);
        b.Ignore(x => x.IsCurrent);

        b.HasIndex(x => new { x.ModuleId, x.EmployeeId }).IsUnique()
            .HasFilter("[ReleasedOn] IS NULL AND [IsDeleted] = 0").HasDatabaseName("UX_ModuleMembers_Current");
        b.HasIndex(x => new { x.EmployeeId, x.ReleasedOn });

        b.HasOne(x => x.Module).WithMany().HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProjectTaskConfiguration : IEntityTypeConfiguration<ProjectTask>
{
    public void Configure(EntityTypeBuilder<ProjectTask> b)
    {
        b.ToTable("ProjectTasks", Schemas.Projects, t =>
        {
            t.HasCheckConstraint("CK_ProjectTasks_Progress", "[ProgressPercent] BETWEEN 0 AND 100");
            t.HasCheckConstraint("CK_ProjectTasks_EstimatedHours", "[EstimatedHours] IS NULL OR [EstimatedHours] >= 0");
            t.HasCheckConstraint("CK_ProjectTasks_Dates", "[DueDate] IS NULL OR [StartDate] IS NULL OR [DueDate] >= [StartDate]");
        });
        b.ConfigureAuditable();
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(4000);
        b.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.EstimatedHours).HasPrecision(7, 2);
        b.Property(x => x.BlockedReason).HasMaxLength(500);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Ignore(x => x.IsClosed);

        b.HasIndex(x => new { x.ProjectId, x.TaskNumber }).IsUnique();
        b.HasIndex(x => new { x.ModuleId, x.Status });
        b.HasIndex(x => new { x.ProjectId, x.Status, x.DueDate });
        b.HasIndex(x => new { x.Status, x.DueDate });

        b.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Module).WithMany().HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.CreatedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TaskAssignmentConfiguration : IEntityTypeConfiguration<TaskAssignment>
{
    public void Configure(EntityTypeBuilder<TaskAssignment> b)
    {
        b.ToTable("TaskAssignments", Schemas.Projects, t =>
            t.HasCheckConstraint("CK_TaskAssignments_Dates", "[ReleasedOn] IS NULL OR [ReleasedOn] >= [AssignedOn]"));
        b.ConfigureAuditable();
        b.Ignore(x => x.IsCurrent);

        b.HasIndex(x => new { x.TaskId, x.EmployeeId }).IsUnique()
            .HasFilter("[ReleasedOn] IS NULL AND [IsDeleted] = 0").HasDatabaseName("UX_TaskAssignments_Current");
        b.HasIndex(x => x.TaskId).IsUnique()
            .HasFilter("[IsPrimary] = 1 AND [ReleasedOn] IS NULL AND [IsDeleted] = 0").HasDatabaseName("UX_TaskAssignments_OnePrimary");
        b.HasIndex(x => new { x.EmployeeId, x.ReleasedOn });

        b.HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ModuleDependencyConfiguration : IEntityTypeConfiguration<ModuleDependency>
{
    public void Configure(EntityTypeBuilder<ModuleDependency> b)
    {
        b.ToTable("ModuleDependencies", Schemas.Projects, t =>
            t.HasCheckConstraint("CK_ModuleDependencies_NotSelf", "[ModuleId] <> [DependsOnModuleId]"));
        b.ConfigureAuditable();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Note).HasMaxLength(300);

        b.HasIndex(x => new { x.ModuleId, x.DependsOnModuleId }).IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [Status] <> 'Rejected'").HasDatabaseName("UX_ModuleDependencies_Pair");
        b.HasIndex(x => x.ProjectId);
        b.HasIndex(x => x.DependsOnModuleId);

        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectModule>().WithMany().HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectModule>().WithMany().HasForeignKey(x => x.DependsOnModuleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.RequestedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.ApprovedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TaskDependencyConfiguration : IEntityTypeConfiguration<TaskDependency>
{
    public void Configure(EntityTypeBuilder<TaskDependency> b)
    {
        b.ToTable("TaskDependencies", Schemas.Projects, t =>
            t.HasCheckConstraint("CK_TaskDependencies_NotSelf", "[TaskId] <> [DependsOnTaskId]"));
        b.ConfigureAuditable();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Note).HasMaxLength(300);

        b.HasIndex(x => new { x.TaskId, x.DependsOnTaskId }).IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [Status] <> 'Rejected'").HasDatabaseName("UX_TaskDependencies_Pair");
        b.HasIndex(x => x.ProjectId);
        b.HasIndex(x => x.DependsOnTaskId);

        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectTask>().WithMany().HasForeignKey(x => x.DependsOnTaskId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.RequestedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.ApprovedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EmployeeWorkUpdateConfiguration : IEntityTypeConfiguration<EmployeeWorkUpdate>
{
    public void Configure(EntityTypeBuilder<EmployeeWorkUpdate> b)
    {
        b.ToTable("EmployeeWorkUpdates", Schemas.Projects, t =>
        {
            t.HasCheckConstraint("CK_EmployeeWorkUpdates_Hours", "[HoursSpent] > 0 AND [HoursSpent] <= 24");
            t.HasCheckConstraint("CK_EmployeeWorkUpdates_Progress", "[ProgressAfter] IS NULL OR [ProgressAfter] BETWEEN 0 AND 100");
        });
        b.ConfigureAuditable();
        b.Property(x => x.HoursSpent).HasPrecision(5, 2);
        b.Property(x => x.Summary).HasMaxLength(2000);
        b.Property(x => x.Blockers).HasMaxLength(1000);

        b.HasIndex(x => new { x.EmployeeId, x.WorkDate });
        b.HasIndex(x => x.TaskId);
        b.HasIndex(x => new { x.ProjectId, x.WorkDate });
        b.HasIndex(x => x.ModuleId);

        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectModule>().WithMany().HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ProjectActivityConfiguration : IEntityTypeConfiguration<ProjectActivity>
{
    public void Configure(EntityTypeBuilder<ProjectActivity> b)
    {
        b.ToTable("ProjectActivities", Schemas.Projects);
        b.Property(x => x.ActorName).HasMaxLength(150);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Summary).HasMaxLength(500);
        b.Property(x => x.Comment).HasMaxLength(2000);
        b.Property(x => x.OldValues).HasMaxLength(-1);
        b.Property(x => x.NewValues).HasMaxLength(-1);

        b.HasIndex(x => new { x.ProjectId, x.OccurredAtUtc });
        b.HasIndex(x => new { x.TaskId, x.OccurredAtUtc });
        b.HasIndex(x => new { x.ModuleId, x.OccurredAtUtc });
        b.HasIndex(x => new { x.ActorEmployeeId, x.OccurredAtUtc });

        b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectModule>().WithMany().HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProjectTask>().WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Employee>().WithMany().HasForeignKey(x => x.ActorEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
