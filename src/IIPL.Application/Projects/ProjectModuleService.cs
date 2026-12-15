using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Common;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Projects;

/// <summary>Task figures for a module. <see cref="ProgressPercent"/> is null when the module has no tasks yet (never invented).</summary>
public sealed record ModuleTaskSummary(int Total, int Completed, int Open, int Blocked, int Overdue, int? ProgressPercent)
{
    public static ModuleTaskSummary Empty { get; } = new(0, 0, 0, 0, 0, null);
}

public sealed record ModuleListItem(
    int Id, string Name, ProjectPriority Priority, ModuleStatus Status, DateOnly? StartDate, DateOnly? DueDate, DateOnly? CompletedOn,
    bool IsCritical, int SortOrder, bool IsOverdue, int MemberCount, IReadOnlyList<string> Leads, ModuleTaskSummary Tasks);

public sealed record ModuleMemberDto(
    int Id, int EmployeeId, string EmployeeCode, string EmployeeName, string Designation, EmploymentStatus EmployeeStatus,
    string? Responsibility, bool IsModuleLead, DateOnly AssignedOn, DateOnly? ReleasedOn);

public sealed record ProjectModulesDto(
    int ProjectId, string ProjectCode, string ProjectName, bool ProjectIsActive, bool ProjectIsArchived, ProjectAccess Access,
    IReadOnlyList<ModuleListItem> Modules);

public sealed record ModuleDetailDto(
    int Id, int ProjectId, string ProjectCode, string ProjectName, bool ProjectIsActive, bool ProjectIsArchived,
    string Name, string? Description, string? Responsibilities, ProjectPriority Priority, ModuleStatus Status,
    DateOnly? StartDate, DateOnly? DueDate, DateOnly? CompletedOn, bool IsCritical, int SortOrder, bool IsOverdue,
    ModuleTaskSummary Tasks, IReadOnlyList<ModuleMemberDto> CurrentMembers, IReadOnlyList<ModuleMemberDto> PastMembers,
    IReadOnlyList<ProjectActivityDto> Activity, ProjectAccess Access, byte[] RowVersion);

public sealed record ModuleInput(
    string Name, string? Description, string? Responsibilities, ProjectPriority Priority, DateOnly? StartDate, DateOnly? DueDate,
    bool IsCritical, int SortOrder);

public sealed record ModuleMemberInput(int EmployeeId, string? Responsibility, bool IsModuleLead, DateOnly? AssignedOn);

public sealed class ModuleInputValidator : AbstractValidator<ModuleInput>
{
    public ModuleInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.Responsibilities).MaximumLength(1000);
        RuleFor(x => x.Priority).IsInEnum();
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 9999);
        RuleFor(x => x.DueDate).GreaterThanOrEqualTo(x => x.StartDate!.Value)
            .When(x => x.StartDate.HasValue && x.DueDate.HasValue).WithMessage("Due date cannot be before the start date.");
    }
}

public sealed class ModuleMemberInputValidator : AbstractValidator<ModuleMemberInput>
{
    public ModuleMemberInputValidator()
    {
        RuleFor(x => x.EmployeeId).GreaterThan(0).WithMessage("Select an employee.");
        RuleFor(x => x.Responsibility).MaximumLength(500);
    }
}

public interface IProjectModuleService
{
    Task<Result<ProjectModulesDto>> ListAsync(int projectId, CancellationToken cancellationToken = default);

    Task<Result<ModuleDetailDto>> GetAsync(int projectId, int moduleId, CancellationToken cancellationToken = default);

    /// <summary>Current project members who are not yet in the module (module members must belong to the project).</summary>
    Task<IReadOnlyList<EmployeePickItem>> ListAssignableMembersAsync(int projectId, int moduleId, CancellationToken cancellationToken = default);

    Task<Result<int>> CreateAsync(int projectId, ModuleInput input, CancellationToken cancellationToken = default);

    Task<Result> UpdateAsync(int projectId, int moduleId, ModuleInput input, byte[]? rowVersion, CancellationToken cancellationToken = default);

    Task<Result> ChangeStatusAsync(int projectId, int moduleId, ModuleStatus status, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(projectId, moduleId, status, overrideDependencies: false, cancellationToken);

    /// <summary>Changes the status; <paramref name="overrideDependencies"/> starts the module despite unfinished prerequisite modules (logged).</summary>
    Task<Result> ChangeStatusAsync(int projectId, int moduleId, ModuleStatus status, bool overrideDependencies, CancellationToken cancellationToken = default);

    Task<Result<int>> AddMemberAsync(int projectId, int moduleId, ModuleMemberInput input, CancellationToken cancellationToken = default);

    Task<Result> UpdateMemberAsync(int projectId, int moduleId, int memberId, string? responsibility, bool isModuleLead,
        CancellationToken cancellationToken = default);

    Task<Result> ReleaseMemberAsync(int projectId, int moduleId, int memberId, DateOnly? releasedOn, CancellationToken cancellationToken = default);
}

/// <summary>Project module management (Phase 2, Step 4): modules, their status and their team. Dependencies come in Step 7.</summary>
public sealed class ProjectModuleService(
    IApplicationDbContext db,
    IProjectAccessService access,
    ProjectActivityWriter activity,
    IAuditService audit,
    TimeProvider clock,
    IValidator<ModuleInput> moduleValidator,
    IValidator<ModuleMemberInput> memberValidator) : IProjectModuleService
{
    private static readonly Error NotAllowed = Error.Forbidden("Module.Forbidden", "You are not allowed to manage the modules of this project.");
    private static readonly Error Archived = Error.Conflict("Project.Archived", "Archived projects are read-only. Restore the project first.");

    // ---------------------------------------------------------------- queries

    public async Task<Result<ProjectModulesDto>> ListAsync(int projectId, CancellationToken cancellationToken = default)
    {
        var (rights, error) = await ViewAccessAsync(projectId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId)
            .Select(p => new { p.Code, p.Name, p.IsActive, p.IsArchived }).FirstAsync(cancellationToken);
        var modules = await db.ProjectModules.AsNoTracking().Where(m => m.ProjectId == projectId)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToListAsync(cancellationToken);
        var ids = modules.Select(m => m.Id).ToList();
        var members = await db.ModuleMembers.AsNoTracking().Where(mm => ids.Contains(mm.ModuleId) && mm.ReleasedOn == null)
            .Select(mm => new { mm.ModuleId, mm.IsModuleLead, Name = mm.Employee!.FirstName + " " + mm.Employee.LastName })
            .ToListAsync(cancellationToken);
        var tasks = await TaskSummariesAsync(projectId, null, cancellationToken);
        var today = Today();

        var items = modules.Select(m => new ModuleListItem(
            m.Id, m.Name, m.Priority, m.Status, m.StartDate, m.DueDate, m.CompletedOn, m.IsCritical, m.SortOrder, m.IsOverdue(today),
            members.Count(x => x.ModuleId == m.Id),
            [.. members.Where(x => x.ModuleId == m.Id && x.IsModuleLead).Select(x => x.Name).Order(StringComparer.Ordinal)],
            tasks.GetValueOrDefault(m.Id, ModuleTaskSummary.Empty))).ToList();

        return new ProjectModulesDto(projectId, project.Code, project.Name, project.IsActive, project.IsArchived, rights!, items);
    }

    public async Task<Result<ModuleDetailDto>> GetAsync(int projectId, int moduleId, CancellationToken cancellationToken = default)
    {
        var (rights, error) = await ViewAccessAsync(projectId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var m = await db.ProjectModules.AsNoTracking().Include(x => x.Project)
            .FirstOrDefaultAsync(x => x.Id == moduleId && x.ProjectId == projectId, cancellationToken);
        if (m is null)
        {
            return CommonErrors.NotFound(nameof(ProjectModule), moduleId);
        }

        var members = await db.ModuleMembers.AsNoTracking().Where(mm => mm.ModuleId == moduleId)
            .Select(mm => new ModuleMemberDto(mm.Id, mm.EmployeeId, mm.Employee!.EmployeeCode, mm.Employee.FirstName + " " + mm.Employee.LastName,
                mm.Employee.Designation!.Name, mm.Employee.Status, mm.Responsibility, mm.IsModuleLead, mm.AssignedOn, mm.ReleasedOn))
            .ToListAsync(cancellationToken);
        var tasks = await TaskSummariesAsync(projectId, moduleId, cancellationToken);
        var log = await db.ProjectActivities.AsNoTracking().Where(a => a.ProjectId == projectId && a.ModuleId == moduleId)
            .OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id).Take(25)
            .Select(a => new ProjectActivityDto(a.Id, a.OccurredAtUtc, a.ActorName, a.Type, a.Summary, a.Comment))
            .ToListAsync(cancellationToken);

        return new ModuleDetailDto(
            m.Id, m.ProjectId, m.Project!.Code, m.Project.Name, m.Project.IsActive, m.Project.IsArchived,
            m.Name, m.Description, m.Responsibilities, m.Priority, m.Status, m.StartDate, m.DueDate, m.CompletedOn, m.IsCritical, m.SortOrder,
            m.IsOverdue(Today()), tasks.GetValueOrDefault(moduleId, ModuleTaskSummary.Empty),
            [.. members.Where(x => x.ReleasedOn is null).OrderByDescending(x => x.IsModuleLead).ThenBy(x => x.EmployeeName, StringComparer.Ordinal)],
            [.. members.Where(x => x.ReleasedOn is not null).OrderByDescending(x => x.ReleasedOn)],
            log, rights!, m.RowVersion);
    }

    public async Task<IReadOnlyList<EmployeePickItem>> ListAssignableMembersAsync(int projectId, int moduleId, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.CanManageModules)
        {
            return [];
        }

        var inModule = db.ModuleMembers.Where(mm => mm.ModuleId == moduleId && mm.ReleasedOn == null).Select(mm => mm.EmployeeId);
        return await db.ProjectMembers.AsNoTracking()
            .Where(pm => pm.ProjectId == projectId && pm.ReleasedOn == null && !inModule.Contains(pm.EmployeeId))
            .Where(pm => pm.Employee!.Status == EmploymentStatus.Active || pm.Employee.Status == EmploymentStatus.Probation
                || pm.Employee.Status == EmploymentStatus.Notice)
            .OrderBy(pm => pm.Employee!.FirstName).ThenBy(pm => pm.Employee!.LastName)
            .Select(pm => new EmployeePickItem(pm.EmployeeId, pm.Employee!.EmployeeCode, pm.Employee.FirstName + " " + pm.Employee.LastName,
                pm.Employee.Department!.Name, pm.Employee.Designation!.Name))
            .ToListAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- module changes

    public async Task<Result<int>> CreateAsync(int projectId, ModuleInput input, CancellationToken cancellationToken = default)
    {
        if (await ProjectChangeErrorAsync(projectId, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await ValidateAsync(projectId, null, input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        ProjectModule module;
        try
        {
            module = new ProjectModule(projectId, input.Name, input.Description, input.Responsibilities, input.Priority,
                input.StartDate, input.DueDate, input.IsCritical, input.SortOrder);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Module.Invalid", ex.Message);
        }

        db.ProjectModules.Add(module);
        var saved = await SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await activity.AddAsync(projectId, ProjectActivityType.ModuleCreated, $"Module \"{module.Name}\" created",
            newValues: Snapshot(module), moduleId: module.Id, cancellationToken: cancellationToken);
        audit.Add("Project.ModuleCreated", nameof(ProjectModule), Id(module.Id), newValues: Snapshot(module));
        saved = await SaveAsync(cancellationToken);
        return saved.IsSuccess ? module.Id : saved.Error;
    }

    public async Task<Result> UpdateAsync(int projectId, int moduleId, ModuleInput input, byte[]? rowVersion, CancellationToken cancellationToken = default)
    {
        var (module, error) = await LoadForChangeAsync(projectId, moduleId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (await ValidateAsync(projectId, moduleId, input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (rowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(module!).Property(e => e.RowVersion).OriginalValue = rowVersion;
        }

        var before = Snapshot(module!);
        try
        {
            module!.Update(input.Name, input.Description, input.Responsibilities, input.Priority, input.StartDate, input.DueDate,
                input.IsCritical, input.SortOrder);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Module.Invalid", ex.Message);
        }

        await activity.AddAsync(projectId, ProjectActivityType.ModuleUpdated, $"Module \"{module.Name}\" updated",
            before, Snapshot(module), moduleId: moduleId, cancellationToken: cancellationToken);
        audit.Add("Project.ModuleUpdated", nameof(ProjectModule), Id(moduleId), before, Snapshot(module));
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> ChangeStatusAsync(int projectId, int moduleId, ModuleStatus status, bool overrideDependencies,
        CancellationToken cancellationToken = default)
    {
        var (module, error) = await LoadForChangeAsync(projectId, moduleId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!Enum.IsDefined(status))
        {
            return Error.Validation("Module.Status", "Select a valid status.");
        }

        if (module!.Status == status)
        {
            return Result.Success();
        }

        if (status == ModuleStatus.Completed && await db.ProjectTasks.AnyAsync(t => t.ModuleId == moduleId
                && t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled, cancellationToken))
        {
            return Error.Conflict("Module.OpenTasks", "The module still has open tasks. Complete or cancel them first.");
        }

        // "Module B cannot start until module A is completed": starting (or completing an unstarted module) needs every Approved
        // prerequisite module finished, unless the manager explicitly overrides (logged).
        var starts = status is ModuleStatus.InProgress or ModuleStatus.Completed && module.Status != ModuleStatus.InProgress;
        var open = starts
            ? await db.ModuleDependencies.Where(d => d.ModuleId == moduleId && d.Status == DependencyStatus.Approved)
                .Join(db.ProjectModules, d => d.DependsOnModuleId, m => m.Id, (d, m) => m)
                .Where(m => m.Status != ModuleStatus.Completed && m.Status != ModuleStatus.Cancelled)
                .Select(m => m.Name).ToListAsync(cancellationToken)
            : [];
        if (open.Count > 0 && !overrideDependencies)
        {
            return Error.Conflict("Module.DependenciesIncomplete",
                $"Module \"{module.Name}\" waits for unfinished module(s): {string.Join(", ", open)}. " +
                "Tick \"Override dependencies\" to start it anyway (the override is logged).");
        }

        var old = module.Status;
        module.ChangeStatus(status, Today());
        await activity.AddAsync(projectId, ProjectActivityType.ModuleStatusChanged,
            $"Module \"{module.Name}\" status changed from {Label(old)} to {Label(status)}{(open.Count > 0 ? " (dependency check overridden)" : string.Empty)}",
            new { Status = old }, new { Status = status, module.CompletedOn, OverriddenPrerequisites = open }, moduleId: moduleId, cancellationToken: cancellationToken);
        audit.Add("Project.ModuleStatusChanged", nameof(ProjectModule), Id(moduleId), new { Status = old }, new { Status = status, OverriddenPrerequisites = open.Count });
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- module team

    public async Task<Result<int>> AddMemberAsync(int projectId, int moduleId, ModuleMemberInput input, CancellationToken cancellationToken = default)
    {
        var (module, error) = await LoadForChangeAsync(projectId, moduleId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (await memberValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (!await db.Projects.AnyAsync(p => p.Id == projectId && p.IsActive, cancellationToken))
        {
            return Error.Conflict("Project.Inactive", "Activate the project before assigning employees.");
        }

        if (module!.IsClosed)
        {
            return Error.Conflict("Module.Closed", "Reopen the module before assigning employees.");
        }

        var projectMember = await db.ProjectMembers.AsNoTracking()
            .Where(pm => pm.ProjectId == projectId && pm.EmployeeId == input.EmployeeId && pm.ReleasedOn == null)
            .Select(pm => new { pm.AssignedOn, pm.Employee!.Status, Name = pm.Employee.FirstName + " " + pm.Employee.LastName })
            .FirstOrDefaultAsync(cancellationToken);
        if (projectMember is null)
        {
            return Error.Validation("Module.NotProjectMember", "Only current members of this project can be assigned to its modules. Add the employee to the project first.");
        }

        if (projectMember.Status is not (EmploymentStatus.Active or EmploymentStatus.Probation or EmploymentStatus.Notice))
        {
            return Error.Validation("Module.EmployeeNotAssignable", "Only active, probation or notice-period employees can be assigned.");
        }

        if (await db.ModuleMembers.AnyAsync(mm => mm.ModuleId == moduleId && mm.EmployeeId == input.EmployeeId && mm.ReleasedOn == null, cancellationToken))
        {
            return Error.Conflict("Module.AlreadyMember", $"{projectMember.Name} is already assigned to this module.");
        }

        var assignedOn = input.AssignedOn ?? Today();
        if (assignedOn < projectMember.AssignedOn)
        {
            return Error.Validation("Module.AssignedBeforeProject",
                $"The module assignment cannot start before {projectMember.Name} joined the project ({projectMember.AssignedOn:dd-MM-yyyy}).");
        }

        ModuleMember member;
        try
        {
            member = new ModuleMember(moduleId, input.EmployeeId, input.Responsibility, input.IsModuleLead, assignedOn);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Module.Invalid", ex.Message);
        }

        db.ModuleMembers.Add(member);
        await activity.AddAsync(projectId, ProjectActivityType.ModuleMemberAdded,
            $"{projectMember.Name} assigned to module \"{module.Name}\"{(input.IsModuleLead ? " as module lead" : string.Empty)}",
            newValues: new { input.EmployeeId, input.Responsibility, input.IsModuleLead, AssignedOn = assignedOn }, moduleId: moduleId,
            cancellationToken: cancellationToken);
        audit.Add("Project.ModuleMemberAdded", nameof(ProjectModule), Id(moduleId), newValues: new { input.EmployeeId, input.Responsibility, input.IsModuleLead });
        var saved = await SaveAsync(cancellationToken);
        return saved.IsSuccess ? member.Id : saved.Error;
    }

    public async Task<Result> UpdateMemberAsync(int projectId, int moduleId, int memberId, string? responsibility, bool isModuleLead,
        CancellationToken cancellationToken = default)
    {
        var (module, error) = await LoadForChangeAsync(projectId, moduleId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var member = await db.ModuleMembers.Include(mm => mm.Employee).FirstOrDefaultAsync(mm => mm.Id == memberId && mm.ModuleId == moduleId, cancellationToken);
        if (member is null)
        {
            return CommonErrors.NotFound(nameof(ModuleMember), memberId);
        }

        var before = new { member.Responsibility, member.IsModuleLead };
        try
        {
            member.Update(responsibility, isModuleLead);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Module.Invalid", ex.Message);
        }

        await activity.AddAsync(projectId, ProjectActivityType.ModuleUpdated,
            $"{member.Employee?.FullName}'s responsibility in module \"{module!.Name}\" updated",
            before, new { member.Responsibility, member.IsModuleLead }, moduleId: moduleId, cancellationToken: cancellationToken);
        audit.Add("Project.ModuleMemberUpdated", nameof(ProjectModule), Id(moduleId), before, new { member.Responsibility, member.IsModuleLead });
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> ReleaseMemberAsync(int projectId, int moduleId, int memberId, DateOnly? releasedOn, CancellationToken cancellationToken = default)
    {
        var (module, error) = await LoadForChangeAsync(projectId, moduleId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var member = await db.ModuleMembers.Include(mm => mm.Employee).FirstOrDefaultAsync(mm => mm.Id == memberId && mm.ModuleId == moduleId, cancellationToken);
        if (member is null)
        {
            return CommonErrors.NotFound(nameof(ModuleMember), memberId);
        }

        if (!member.IsCurrent)
        {
            return Error.Conflict("Module.AlreadyReleased", "This assignment has already been released.");
        }

        var date = releasedOn ?? Today();
        if (date < member.AssignedOn)
        {
            return Error.Validation("Module.ReleaseDate", "The release date cannot be before the assignment date.");
        }

        member.Release(date);
        await activity.AddAsync(projectId, ProjectActivityType.ModuleMemberReleased,
            $"{member.Employee?.FullName} released from module \"{module!.Name}\"",
            new { member.EmployeeId, member.AssignedOn }, new { ReleasedOn = date }, moduleId: moduleId, cancellationToken: cancellationToken);
        audit.Add("Project.ModuleMemberReleased", nameof(ProjectModule), Id(moduleId), newValues: new { member.EmployeeId, ReleasedOn = date });
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<(ProjectAccess? Access, Error? Error)> ViewAccessAsync(int projectId, CancellationToken cancellationToken)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists)
        {
            return (null, CommonErrors.NotFound(nameof(Project), projectId));
        }

        return rights.CanView ? (rights, null) : (null, CommonErrors.OutOfScope);
    }

    private async Task<Error?> ProjectChangeErrorAsync(int projectId, CancellationToken cancellationToken)
    {
        var (rights, error) = await ViewAccessAsync(projectId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!rights!.CanManageModules)
        {
            return NotAllowed;
        }

        return await db.Projects.AnyAsync(p => p.Id == projectId && p.IsArchived, cancellationToken) ? Archived : null;
    }

    private async Task<(ProjectModule? Module, Error? Error)> LoadForChangeAsync(int projectId, int moduleId, CancellationToken cancellationToken)
    {
        if (await ProjectChangeErrorAsync(projectId, cancellationToken) is { } denied)
        {
            return (null, denied);
        }

        var module = await db.ProjectModules.FirstOrDefaultAsync(m => m.Id == moduleId && m.ProjectId == projectId, cancellationToken);
        return module is null ? (null, CommonErrors.NotFound(nameof(ProjectModule), moduleId)) : (module, null);
    }

    private async Task<Error?> ValidateAsync(int projectId, int? moduleId, ModuleInput input, CancellationToken cancellationToken)
    {
        if (await moduleValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        return await db.ProjectModules.AnyAsync(m => m.ProjectId == projectId && m.Id != moduleId && m.Name == name, cancellationToken)
            ? Error.Conflict("Module.Duplicate", $"This project already has a module named \"{name}\".")
            : null;
    }

    /// <summary>Per-module task figures; progress is weighted by estimated hours and stays null for modules without tasks.</summary>
    private async Task<Dictionary<int, ModuleTaskSummary>> TaskSummariesAsync(int projectId, int? moduleId, CancellationToken cancellationToken)
    {
        var today = Today();
        var rows = await db.ProjectTasks.AsNoTracking()
            .Where(t => t.ProjectId == projectId && (moduleId == null || t.ModuleId == moduleId))
            .Select(t => new { t.ModuleId, t.Status, t.ProgressPercent, t.EstimatedHours, t.DueDate })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.ModuleId).ToDictionary(g => g.Key, g => new ModuleTaskSummary(
            g.Count(),
            g.Count(t => t.Status == ProjectTaskStatus.Completed),
            g.Count(t => t.Status is not (ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled)),
            g.Count(t => t.Status == ProjectTaskStatus.Blocked),
            g.Count(t => t.DueDate < today && t.Status is not (ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled)),
            ProgressCalculator.Weighted(g.Select(t => new TaskProgressInput(t.Status, t.ProgressPercent, t.EstimatedHours)))));
    }

    private async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (DbUpdateException)
        {
            return Error.Conflict("Module.SaveConflict", "The change conflicts with existing data (for example a duplicate module name or assignment).");
        }
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    private static object Snapshot(ProjectModule m) => new
    {
        m.Name, m.Priority, m.Status, m.StartDate, m.DueDate, m.IsCritical, m.SortOrder, m.Responsibilities,
    };

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static string Label(ModuleStatus status) => ProjectLabels.Of(status);
}
