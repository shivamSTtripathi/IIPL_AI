using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Organization;
using IIPL.Domain.Common;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using IIPL.Shared.Paging;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.Projects;

public sealed record ProjectFilter(string? Search, ProjectStatus? Status, int? DepartmentId, bool IncludeArchived = false, bool MineOnly = false,
    int Page = 1, int PageSize = 20);

public sealed record ProjectListItem(int Id, string Code, string Name, ProjectStatus Status, ProjectPriority Priority, string? ManagerName,
    string? Department, int MemberCount, DateOnly? StartDate, DateOnly? ExpectedEndDate, bool IsActive, bool IsArchived, bool IsOverdue, bool IsSampleData);

public sealed record ProjectMemberDto(int Id, int EmployeeId, string EmployeeCode, string EmployeeName, string Department, string Designation,
    EmploymentStatus EmployeeStatus, ProjectMemberRole Role, string? Responsibility, DateOnly AssignedOn, DateOnly? ReleasedOn, string? ReleaseReason);

public sealed record ProjectActivityDto(long Id, DateTime OccurredAtUtc, string ActorName, ProjectActivityType Type, string Summary, string? Comment);

/// <summary>Task figures for a project. <see cref="ProgressPercent"/> is weighted by estimated hours and null when there are no tasks.</summary>
public sealed record ProjectTaskCounts(int Total, int Completed, int Open, int Blocked, int Overdue, int? ProgressPercent = null);

public sealed record ProjectDetailDto(
    int Id, string Code, string Name, string? Description, string? Objectives, int? DepartmentId, string? Department,
    int? ProjectManagerEmployeeId, string? ProjectManagerName, ProjectPriority Priority, ProjectStatus Status,
    DateOnly? StartDate, DateOnly? ExpectedEndDate, DateOnly? ActualEndDate, bool IsActive, bool IsArchived, DateTime? ArchivedAtUtc,
    bool IsOverdue, bool IsSampleData, int ModuleCount, ProjectTaskCounts Tasks,
    IReadOnlyList<ProjectMemberDto> CurrentMembers, IReadOnlyList<ProjectMemberDto> PastMembers, IReadOnlyList<ProjectActivityDto> Activity,
    ProjectAccess Access, byte[] RowVersion, DateTime CreatedAtUtc, string? CreatedBy);

/// <summary>Create/edit input. <see cref="Status"/> is the initial status on create; on edit a change goes through the status rules.</summary>
public sealed record ProjectInput(
    string Code, string Name, string? Description, string? Objectives, int? DepartmentId, int? ProjectManagerEmployeeId,
    ProjectPriority Priority, ProjectStatus Status, DateOnly? StartDate, DateOnly? ExpectedEndDate, byte[]? RowVersion = null);

public sealed record ProjectMemberInput(int EmployeeId, ProjectMemberRole Role, string? Responsibility, DateOnly? AssignedOn);

public sealed record EmployeePickItem(int Id, string Code, string Name, string Department, string Designation);

public sealed record ProjectPickItem(int Id, string Code, string Name, ProjectStatus Status);

public sealed record ProjectLookups(IReadOnlyList<LookupItem> Departments, IReadOnlyList<EmployeePickItem> Employees);

public sealed class ProjectInputValidator : AbstractValidator<ProjectInput>
{
    public ProjectInputValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(Project.CodeMaxLength)
            .Matches("^[A-Za-z0-9][A-Za-z0-9-]*$").WithMessage("Code may contain only letters, digits and hyphens.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Project.NameMaxLength);
        RuleFor(x => x.Description).MaximumLength(Project.TextMaxLength);
        RuleFor(x => x.Objectives).MaximumLength(Project.TextMaxLength);
        RuleFor(x => x.Priority).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.ExpectedEndDate).GreaterThanOrEqualTo(x => x.StartDate)
            .When(x => x.StartDate.HasValue && x.ExpectedEndDate.HasValue)
            .WithMessage("Expected completion date cannot be before the start date.");
    }
}

public sealed class ProjectMemberInputValidator : AbstractValidator<ProjectMemberInput>
{
    public ProjectMemberInputValidator()
    {
        RuleFor(x => x.EmployeeId).GreaterThan(0).WithMessage("Select an employee.");
        RuleFor(x => x.Role).IsInEnum()
            .NotEqual(ProjectMemberRole.Manager).WithMessage("Set the project manager in the project details instead.");
        RuleFor(x => x.Responsibility).MaximumLength(ProjectMember.ResponsibilityMaxLength);
    }
}

public interface IProjectService
{
    Task<PagedResult<ProjectListItem>> ListAsync(ProjectFilter filter, CancellationToken cancellationToken = default);
    Task<Result<ProjectDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProjectPickItem>> ListAssignableAsync(CancellationToken cancellationToken = default);
    Task<ProjectLookups> GetLookupsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EmployeePickItem>> SearchEmployeesAsync(string? search, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProjectActivityDto>> GetActivityAsync(int id, int take, CancellationToken cancellationToken = default);

    Task<Result<int>> CreateAsync(ProjectInput input, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(int id, ProjectInput input, CancellationToken cancellationToken = default);
    Task<Result> ChangeStatusAsync(int id, ProjectStatus status, CancellationToken cancellationToken = default);
    Task<Result> SetActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default);
    Task<Result> ArchiveAsync(int id, CancellationToken cancellationToken = default);
    Task<Result> RestoreAsync(int id, CancellationToken cancellationToken = default);

    Task<Result<int>> AddMemberAsync(int projectId, ProjectMemberInput input, CancellationToken cancellationToken = default);
    Task<Result> UpdateMemberAsync(int projectId, int memberId, ProjectMemberRole role, string? responsibility, CancellationToken cancellationToken = default);
    Task<Result> ReleaseMemberAsync(int projectId, int memberId, DateOnly? releasedOn, string? reason, CancellationToken cancellationToken = default);
}

/// <summary>Project master management (Phase 2, Step 3): projects, status, project manager and member assignment with history.</summary>
public sealed class ProjectService(
    IApplicationDbContext db,
    IProjectAccessService access,
    ICurrentUser currentUser,
    ProjectActivityWriter activity,
    IAuditService audit,
    TimeProvider clock,
    IValidator<ProjectInput> projectValidator,
    IValidator<ProjectMemberInput> memberValidator) : IProjectService
{
    private static readonly Error NotAllowed = Error.Forbidden("Project.Forbidden", "You are not allowed to change this project.");
    private static readonly Error Archived = Error.Conflict("Project.Archived", "Archived projects are read-only. Restore the project first.");

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<ProjectListItem>> ListAsync(ProjectFilter filter, CancellationToken cancellationToken = default)
    {
        var query = (await access.VisibleProjectsAsync(cancellationToken)).AsNoTracking();
        if (!filter.IncludeArchived)
        {
            query = query.Where(p => !p.IsArchived);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            query = query.Where(p => p.Name.Contains(s) || p.Code.Contains(s));
        }

        if (filter.Status is { } status)
        {
            query = query.Where(p => p.Status == status);
        }

        if (filter.DepartmentId is { } dep)
        {
            query = query.Where(p => p.DepartmentId == dep);
        }

        if (filter.MineOnly)
        {
            var me = currentUser.EmployeeId ?? -1;
            query = query.Where(p => p.ProjectManagerEmployeeId == me || db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.EmployeeId == me && m.ReleasedOn == null));
        }

        var page = new PageRequest(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var today = Today();
        var items = await query
            .OrderBy(p => p.IsArchived).ThenBy(p => p.Name)
            .Skip(page.Skip).Take(page.SafePageSize)
            .Select(p => new ProjectListItem(
                p.Id, p.Code, p.Name, p.Status, p.Priority,
                p.ProjectManager == null ? null : p.ProjectManager.FirstName + " " + p.ProjectManager.LastName,
                p.Department == null ? null : p.Department.Name,
                db.ProjectMembers.Count(m => m.ProjectId == p.Id && m.ReleasedOn == null),
                p.StartDate, p.ExpectedEndDate, p.IsActive, p.IsArchived,
                p.ExpectedEndDate < today && p.Status != ProjectStatus.Completed && p.Status != ProjectStatus.Cancelled,
                p.IsSampleData))
            .ToListAsync(cancellationToken);
        return new PagedResult<ProjectListItem>(items, page.SafePage, page.SafePageSize, total);
    }

    public async Task<Result<ProjectDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(id, cancellationToken);
        if (!rights.Exists)
        {
            return CommonErrors.NotFound(nameof(Project), id);
        }

        if (!rights.CanView)
        {
            return CommonErrors.OutOfScope;
        }

        var p = await db.Projects.AsNoTracking().Include(x => x.Department).Include(x => x.ProjectManager)
            .FirstAsync(x => x.Id == id, cancellationToken);
        var members = await MembersQuery(id).ToListAsync(cancellationToken);
        var today = Today();
        var tasks = await db.ProjectTasks.AsNoTracking().Where(t => t.ProjectId == id)
            .GroupBy(_ => 1)
            .Select(g => new ProjectTaskCounts(
                g.Count(),
                g.Count(t => t.Status == ProjectTaskStatus.Completed),
                g.Count(t => t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled),
                g.Count(t => t.Status == ProjectTaskStatus.Blocked),
                g.Count(t => t.DueDate < today && t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled)))
            .FirstOrDefaultAsync(cancellationToken) ?? new ProjectTaskCounts(0, 0, 0, 0, 0);
        var progressRows = await db.ProjectTasks.AsNoTracking().Where(t => t.ProjectId == id)
            .Select(t => new TaskProgressInput(t.Status, t.ProgressPercent, t.EstimatedHours)).ToListAsync(cancellationToken);
        tasks = tasks with { ProgressPercent = ProgressCalculator.Weighted(progressRows) };
        var moduleCount = await db.ProjectModules.CountAsync(m => m.ProjectId == id, cancellationToken);

        return new ProjectDetailDto(
            p.Id, p.Code, p.Name, p.Description, p.Objectives, p.DepartmentId, p.Department?.Name,
            p.ProjectManagerEmployeeId, p.ProjectManager?.FullName, p.Priority, p.Status,
            p.StartDate, p.ExpectedEndDate, p.ActualEndDate, p.IsActive, p.IsArchived, p.ArchivedAtUtc,
            p.IsOverdue(today), p.IsSampleData, moduleCount, tasks,
            [.. members.Where(m => m.ReleasedOn is null).OrderBy(m => m.Role).ThenBy(m => m.EmployeeName)],
            [.. members.Where(m => m.ReleasedOn is not null).OrderByDescending(m => m.ReleasedOn)],
            await GetActivityAsync(id, 25, cancellationToken),
            rights, p.RowVersion, p.CreatedAtUtc, p.CreatedBy);
    }

    public async Task<IReadOnlyList<ProjectActivityDto>> GetActivityAsync(int id, int take, CancellationToken cancellationToken = default)
    {
        if (!(await access.GetAccessAsync(id, cancellationToken)).CanView)
        {
            return [];
        }

        return await db.ProjectActivities.AsNoTracking()
            .Where(a => a.ProjectId == id)
            .OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id)
            .Take(Math.Clamp(take, 1, 200))
            .Select(a => new ProjectActivityDto(a.Id, a.OccurredAtUtc, a.ActorName, a.Type, a.Summary, a.Comment))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Active, non-archived projects the user can see: every new project appears here immediately for assignment screens.</summary>
    public async Task<IReadOnlyList<ProjectPickItem>> ListAssignableAsync(CancellationToken cancellationToken = default) =>
        await (await access.VisibleProjectsAsync(cancellationToken)).AsNoTracking()
            .Where(p => p.IsActive && !p.IsArchived)
            .OrderBy(p => p.Name)
            .Select(p => new ProjectPickItem(p.Id, p.Code, p.Name, p.Status))
            .ToListAsync(cancellationToken);

    public async Task<ProjectLookups> GetLookupsAsync(CancellationToken cancellationToken = default) =>
        new(await db.Departments.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.Name).Select(d => new LookupItem(d.Id, d.Name)).ToListAsync(cancellationToken),
            await SearchEmployeesAsync(null, cancellationToken));

    public async Task<IReadOnlyList<EmployeePickItem>> SearchEmployeesAsync(string? search, CancellationToken cancellationToken = default)
    {
        var query = AssignableEmployees().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            query = query.Where(e => e.FirstName.Contains(s) || e.LastName.Contains(s) || e.EmployeeCode.Contains(s));
        }

        return await query.OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new EmployeePickItem(e.Id, e.EmployeeCode, e.FirstName + " " + e.LastName, e.Department!.Name, e.Designation!.Name))
            .Take(500)
            .ToListAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- project commands

    public async Task<Result<int>> CreateAsync(ProjectInput input, CancellationToken cancellationToken = default)
    {
        if (!(await access.GetPermissionsAsync(cancellationToken)).Contains(P.Create))
        {
            return NotAllowed;
        }

        if (await Validate(input, null, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        try
        {
            return await db.ExecuteInTransactionAsync<Result<int>>(async ct =>
            {
                var today = Today();
                var project = new Project(input.Code, input.Name, input.Description, input.Objectives, input.DepartmentId, input.Priority,
                    input.Status, input.StartDate, input.ExpectedEndDate);
                db.Projects.Add(project);
                await db.SaveChangesAsync(ct);

                await ApplyManagerAsync(project, input.ProjectManagerEmployeeId, today, ct);
                await activity.AddAsync(project.Id, ProjectActivityType.ProjectCreated, $"Project {project.Code} created", newValues: Snapshot(project),
                    cancellationToken: ct);
                audit.Add("Project.Created", nameof(Project), Id(project.Id), newValues: Snapshot(project));
                await db.SaveChangesAsync(ct);
                return project.Id;
            }, cancellationToken);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Project.Invalid", ex.Message);
        }
        catch (DbUpdateException)
        {
            return Error.Conflict("Project.Duplicate", "A project with this code or name already exists.");
        }
    }

    public async Task<Result> UpdateAsync(int id, ProjectInput input, CancellationToken cancellationToken = default)
    {
        var (project, rights, error) = await LoadForChangeAsync(id, r => r.CanEdit, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (project!.IsArchived)
        {
            return Archived;
        }

        if (input.ProjectManagerEmployeeId != project.ProjectManagerEmployeeId && !rights!.CanManage)
        {
            return Error.Forbidden("Project.ManagerForbidden", "Only users with 'Manage projects' can change the project manager.");
        }

        if (await Validate(input, id, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (input.Status != project.Status && await StatusBlockerAsync(project, input.Status, cancellationToken) is { } blocked)
        {
            return blocked;
        }

        try
        {
            SetOriginalRowVersion(project, input.RowVersion);
            var old = Snapshot(project);
            var today = Today();
            project.Update(input.Code, input.Name, input.Description, input.Objectives, input.DepartmentId, input.Priority, input.StartDate,
                input.ExpectedEndDate);
            if (input.Status != project.Status)
            {
                var from = project.Status;
                project.ChangeStatus(input.Status, today);
                await activity.AddAsync(id, ProjectActivityType.StatusChanged, $"Status changed from {Label(from)} to {Label(input.Status)}",
                    new { Status = from }, new { project.Status }, cancellationToken: cancellationToken);
            }

            await ApplyManagerAsync(project, input.ProjectManagerEmployeeId, today, cancellationToken);
            await activity.AddAsync(id, ProjectActivityType.ProjectUpdated, "Project details updated", old, Snapshot(project), cancellationToken: cancellationToken);
            audit.Add("Project.Updated", nameof(Project), Id(id), old, Snapshot(project));
            return await SaveAsync(cancellationToken);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Project.Invalid", ex.Message);
        }
    }

    public async Task<Result> ChangeStatusAsync(int id, ProjectStatus status, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status))
        {
            return Error.Validation("Project.Status", "Unknown project status.");
        }

        var (project, _, error) = await LoadForChangeAsync(id, r => r.CanEdit, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (project!.IsArchived)
        {
            return Archived;
        }

        if (project.Status == status)
        {
            return Result.Success();
        }

        if (await StatusBlockerAsync(project, status, cancellationToken) is { } blocked)
        {
            return blocked;
        }

        var from = project.Status;
        project.ChangeStatus(status, Today());
        await activity.AddAsync(id, ProjectActivityType.StatusChanged, $"Status changed from {Label(from)} to {Label(status)}",
            new { Status = from }, new { project.Status }, cancellationToken: cancellationToken);
        audit.Add("Project.StatusChanged", nameof(Project), Id(id), new { Status = from }, new { project.Status });
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> SetActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var (project, _, error) = await LoadForChangeAsync(id, r => r.CanManage, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (project!.IsActive == isActive)
        {
            return Result.Success();
        }

        try
        {
            project.SetActive(isActive);
        }
        catch (DomainException ex)
        {
            return Error.Conflict("Project.Invalid", ex.Message);
        }

        await activity.AddAsync(id, isActive ? ProjectActivityType.Activated : ProjectActivityType.Deactivated,
            isActive ? "Project activated" : "Project deactivated (hidden from assignment)", cancellationToken: cancellationToken);
        audit.Add(isActive ? "Project.Activated" : "Project.Deactivated", nameof(Project), Id(id));
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> ArchiveAsync(int id, CancellationToken cancellationToken = default)
    {
        var (project, _, error) = await LoadForChangeAsync(id, r => r.CanManage, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (project!.IsArchived)
        {
            return Result.Success();
        }

        try
        {
            project.Archive(clock.GetUtcNow().UtcDateTime);
        }
        catch (DomainException ex)
        {
            return Error.Conflict("Project.NotClosed", ex.Message);
        }

        await activity.AddAsync(id, ProjectActivityType.Archived, "Project archived", cancellationToken: cancellationToken);
        audit.Add("Project.Archived", nameof(Project), Id(id));
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> RestoreAsync(int id, CancellationToken cancellationToken = default)
    {
        var (project, _, error) = await LoadForChangeAsync(id, r => r.CanManage, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!project!.IsArchived)
        {
            return Result.Success();
        }

        project.Restore();
        await activity.AddAsync(id, ProjectActivityType.Restored, "Project restored from archive", cancellationToken: cancellationToken);
        audit.Add("Project.Restored", nameof(Project), Id(id));
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- members

    public async Task<Result<int>> AddMemberAsync(int projectId, ProjectMemberInput input, CancellationToken cancellationToken = default)
    {
        var (project, _, error) = await LoadForChangeAsync(projectId, r => r.CanAssignMembers, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!project!.IsActive || project.IsArchived)
        {
            return Error.Conflict("Project.Inactive", "Activate the project before assigning employees.");
        }

        if (await memberValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var employee = await AssignableEmployees().AsNoTracking().Where(e => e.Id == input.EmployeeId)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName }).FirstOrDefaultAsync(cancellationToken);
        if (employee is null)
        {
            return Error.Validation("Project.EmployeeNotAssignable", "Only active, probation or notice-period employees can be assigned.");
        }

        if (await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.EmployeeId == input.EmployeeId && m.ReleasedOn == null, cancellationToken))
        {
            return Error.Conflict("Project.AlreadyMember", $"{employee.Name} is already assigned to this project.");
        }

        ProjectMember member;
        try
        {
            member = new ProjectMember(projectId, input.EmployeeId, input.Role, input.Responsibility, input.AssignedOn ?? Today());
        }
        catch (DomainException ex)
        {
            return Error.Validation("Project.Invalid", ex.Message);
        }

        db.ProjectMembers.Add(member);
        await activity.AddAsync(projectId, ProjectActivityType.MemberAdded, $"{employee.Name} assigned as {Label(input.Role)}",
            newValues: new { input.EmployeeId, input.Role, input.Responsibility, member.AssignedOn }, cancellationToken: cancellationToken);
        audit.Add("Project.MemberAdded", nameof(Project), Id(projectId), newValues: new { input.EmployeeId, input.Role, input.Responsibility });
        var saved = await SaveAsync(cancellationToken);
        return saved.IsSuccess ? member.Id : saved.Error;
    }

    public async Task<Result> UpdateMemberAsync(int projectId, int memberId, ProjectMemberRole role, string? responsibility, CancellationToken cancellationToken = default)
    {
        var (project, _, error) = await LoadForChangeAsync(projectId, r => r.CanAssignMembers, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (project!.IsArchived)
        {
            return Archived;
        }

        var member = await db.ProjectMembers.Include(m => m.Employee).FirstOrDefaultAsync(m => m.Id == memberId && m.ProjectId == projectId, cancellationToken);
        if (member is null)
        {
            return CommonErrors.NotFound(nameof(ProjectMember), memberId);
        }

        var isManager = member.EmployeeId == project.ProjectManagerEmployeeId;
        if (role == ProjectMemberRole.Manager && !isManager)
        {
            return Error.Validation("Project.ManagerRole", "Set the project manager in the project details instead.");
        }

        try
        {
            var old = new { member.Role, member.Responsibility };
            member.Update(isManager ? ProjectMemberRole.Manager : role, responsibility);
            await activity.AddAsync(projectId, ProjectActivityType.MemberUpdated, $"{member.Employee?.FullName} now {Label(member.Role)}",
                old, new { member.Role, member.Responsibility }, cancellationToken: cancellationToken);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Project.Invalid", ex.Message);
        }

        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> ReleaseMemberAsync(int projectId, int memberId, DateOnly? releasedOn, string? reason, CancellationToken cancellationToken = default)
    {
        var (project, _, error) = await LoadForChangeAsync(projectId, r => r.CanAssignMembers, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (project!.IsArchived)
        {
            return Archived;
        }

        var member = await db.ProjectMembers.Include(m => m.Employee).FirstOrDefaultAsync(m => m.Id == memberId && m.ProjectId == projectId, cancellationToken);
        if (member is null)
        {
            return CommonErrors.NotFound(nameof(ProjectMember), memberId);
        }

        if (member.ReleasedOn is null && member.EmployeeId == project.ProjectManagerEmployeeId)
        {
            return Error.Conflict("Project.ReleaseManager", "Assign a different project manager before releasing the current one.");
        }

        var date = releasedOn ?? Today();
        try
        {
            member.Release(date, reason);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Project.Invalid", ex.Message);
        }

        // Module and task responsibilities in this project end with the project assignment (they stay visible as history).
        var modules = await db.ModuleMembers
            .Where(mm => mm.EmployeeId == member.EmployeeId && mm.ReleasedOn == null && db.ProjectModules.Any(pm => pm.Id == mm.ModuleId && pm.ProjectId == projectId))
            .ToListAsync(cancellationToken);
        modules.ForEach(mm => mm.Release(date));
        var tasks = await db.TaskAssignments
            .Where(ta => ta.EmployeeId == member.EmployeeId && ta.ReleasedOn == null && db.ProjectTasks.Any(t => t.Id == ta.TaskId && t.ProjectId == projectId))
            .ToListAsync(cancellationToken);
        tasks.ForEach(ta => ta.Release(date));

        await activity.AddAsync(projectId, ProjectActivityType.MemberReleased, $"{member.Employee?.FullName} released from the project",
            newValues: new { member.EmployeeId, ReleasedOn = date, Reason = reason, ModulesReleased = modules.Count, TasksReleased = tasks.Count },
            comment: reason, cancellationToken: cancellationToken);
        audit.Add("Project.MemberReleased", nameof(Project), Id(projectId), newValues: new { member.EmployeeId, ReleasedOn = date, Reason = reason });
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private IQueryable<Employee> AssignableEmployees() =>
        db.Employees.Where(e => e.Status == EmploymentStatus.Active || e.Status == EmploymentStatus.Probation || e.Status == EmploymentStatus.Notice);

    private IQueryable<ProjectMemberDto> MembersQuery(int projectId) =>
        db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId)
            .Select(m => new ProjectMemberDto(m.Id, m.EmployeeId, m.Employee!.EmployeeCode, m.Employee.FirstName + " " + m.Employee.LastName,
                m.Employee.Department!.Name, m.Employee.Designation!.Name, m.Employee.Status, m.Role, m.Responsibility, m.AssignedOn, m.ReleasedOn,
                m.ReleaseReason));

    private async Task<(Project? Project, ProjectAccess? Access, Error? Error)> LoadForChangeAsync(int id, Func<ProjectAccess, bool> allowed,
        CancellationToken cancellationToken)
    {
        var rights = await access.GetAccessAsync(id, cancellationToken);
        if (!rights.Exists)
        {
            return (null, null, CommonErrors.NotFound(nameof(Project), id));
        }

        if (!rights.CanView)
        {
            return (null, null, CommonErrors.OutOfScope);
        }

        if (!allowed(rights))
        {
            return (null, null, NotAllowed);
        }

        var project = await db.Projects.FirstAsync(p => p.Id == id, cancellationToken);
        return (project, rights, null);
    }

    private async Task<Error?> Validate(ProjectInput input, int? id, CancellationToken cancellationToken)
    {
        if (await projectValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var code = input.Code.Trim().ToUpperInvariant();
        var name = input.Name.Trim();
        if (await db.Projects.AnyAsync(p => p.Id != id && (p.Code == code || p.Name == name), cancellationToken))
        {
            return Error.Conflict("Project.Duplicate", "A project with this code or name already exists.");
        }

        if (input.DepartmentId is { } dep && !await db.Departments.AnyAsync(d => d.Id == dep, cancellationToken))
        {
            return Error.Validation("Project.Department", "Select a valid department.");
        }

        if (input.ProjectManagerEmployeeId is { } pm && !await AssignableEmployees().AnyAsync(e => e.Id == pm, cancellationToken))
        {
            return Error.Validation("Project.Manager", "The project manager must be an active, probation or notice-period employee.");
        }

        return null;
    }

    /// <summary>A project can be completed only when every non-cancelled task is completed.</summary>
    private async Task<Error?> StatusBlockerAsync(Project project, ProjectStatus status, CancellationToken cancellationToken)
    {
        if (status == ProjectStatus.Completed && project.Id != 0 && await db.ProjectTasks.AnyAsync(
                t => t.ProjectId == project.Id && t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled, cancellationToken))
        {
            return Error.Conflict("Project.OpenTasks", "The project still has open tasks. Complete or cancel them first.");
        }

        return null;
    }

    /// <summary>Keeps the manager's membership row in step: the new manager gets an active Manager row, the old one is released (history kept).</summary>
    private async Task ApplyManagerAsync(Project project, int? managerId, DateOnly today, CancellationToken cancellationToken)
    {
        var oldId = project.ProjectManagerEmployeeId;
        if (oldId == managerId && (managerId is null || await db.ProjectMembers.AnyAsync(
                m => m.ProjectId == project.Id && m.EmployeeId == managerId && m.ReleasedOn == null && m.Role == ProjectMemberRole.Manager, cancellationToken)))
        {
            return;
        }

        project.SetManager(managerId);
        if (oldId is { } previous && previous != managerId)
        {
            var oldRow = await db.ProjectMembers.FirstOrDefaultAsync(
                m => m.ProjectId == project.Id && m.EmployeeId == previous && m.ReleasedOn == null && m.Role == ProjectMemberRole.Manager, cancellationToken);
            oldRow?.Release(today < oldRow.AssignedOn ? oldRow.AssignedOn : today, "Replaced as project manager");
        }

        if (managerId is { } next)
        {
            var row = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == project.Id && m.EmployeeId == next && m.ReleasedOn == null, cancellationToken);
            if (row is null)
            {
                db.ProjectMembers.Add(new ProjectMember(project.Id, next, ProjectMemberRole.Manager, "Project manager", today));
            }
            else
            {
                row.Update(ProjectMemberRole.Manager, row.Responsibility ?? "Project manager");
            }
        }

        var name = managerId is { } id
            ? await db.Employees.AsNoTracking().Where(e => e.Id == id).Select(e => e.FirstName + " " + e.LastName).FirstOrDefaultAsync(cancellationToken)
            : null;
        await activity.AddAsync(project.Id, ProjectActivityType.ManagerChanged, name is null ? "Project manager removed" : $"{name} assigned as project manager",
            new { ProjectManagerEmployeeId = oldId }, new { ProjectManagerEmployeeId = managerId }, cancellationToken: cancellationToken);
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
            return Error.Conflict("Project.SaveConflict", "The change conflicts with existing data (for example a duplicate code, name or assignment).");
        }
    }

    private void SetOriginalRowVersion(Project project, byte[]? rowVersion)
    {
        if (rowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(project).Property(e => e.RowVersion).OriginalValue = rowVersion;
        }
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    private static object Snapshot(Project p) => new
    {
        p.Code, p.Name, p.Description, p.Objectives, p.DepartmentId, p.ProjectManagerEmployeeId, p.Priority, p.Status, p.StartDate, p.ExpectedEndDate,
    };

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static string Label(ProjectStatus status) => ProjectLabels.Of(status);

    private static string Label(ProjectMemberRole role) => role.ToString().ToLowerInvariant();
}

/// <summary>Display names for project enums (shared by services and views).</summary>
public static class ProjectLabels
{
    public static string Of(ProjectStatus status) => status switch
    {
        ProjectStatus.NotStarted => "Not started",
        ProjectStatus.InProgress => "In progress",
        ProjectStatus.OnHold => "On hold",
        _ => status.ToString(),
    };

    public static string Of(ProjectTaskStatus status) => status switch
    {
        ProjectTaskStatus.ToDo => "To do",
        ProjectTaskStatus.InProgress => "In progress",
        ProjectTaskStatus.UnderReview => "Under review",
        _ => status.ToString(),
    };

    public static string Of(ModuleStatus status) => status switch
    {
        ModuleStatus.NotStarted => "Not started",
        ModuleStatus.InProgress => "In progress",
        ModuleStatus.OnHold => "On hold",
        _ => status.ToString(),
    };
}
