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

namespace IIPL.Application.Projects;

public sealed record TaskFilter(
    int? ProjectId = null, int? ModuleId = null, ProjectTaskStatus? Status = null, int? AssigneeId = null, string? Search = null,
    bool OpenOnly = false, bool OverdueOnly = false, int Page = 1, int PageSize = 25);

public sealed record TaskListItem(
    int Id, int ProjectId, string ProjectCode, int ModuleId, string ModuleName, string Key, string Title, ProjectPriority Priority,
    ProjectTaskStatus Status, int ProgressPercent, DateOnly? StartDate, DateOnly? DueDate, bool IsOverdue, string? BlockedReason,
    IReadOnlyList<string> Assignees);

public sealed record TaskAssigneeDto(
    int Id, int EmployeeId, string EmployeeCode, string EmployeeName, string Designation, EmploymentStatus EmployeeStatus, bool IsPrimary,
    DateOnly AssignedOn, DateOnly? ReleasedOn);

public sealed record WorkUpdateDto(
    int Id, DateOnly WorkDate, int EmployeeId, string EmployeeName, int ProjectId, string ProjectCode, string? ModuleName, int? TaskId,
    string? TaskKey, decimal HoursSpent, string Summary, string? Blockers, int? ProgressAfter, DateTime CreatedAtUtc);

/// <summary>What the current user may do with a task.</summary>
public sealed record TaskRights(bool CanManage, bool IsAssignee, bool CanUpdateProgress, bool CanComment, IReadOnlyList<ProjectTaskStatus> AllowedStatuses);

public sealed record TaskDetailDto(
    int Id, string Key, int ProjectId, string ProjectCode, string ProjectName, bool ProjectIsArchived, int ModuleId, string ModuleName,
    string Title, string? Description, ProjectPriority Priority, ProjectTaskStatus Status, int ProgressPercent,
    DateOnly? StartDate, DateOnly? DueDate, DateTime? StartedAtUtc, DateTime? CompletedAtUtc, decimal? EstimatedHours, decimal ActualHours,
    string? BlockedReason, string? Remarks, string? CreatedBy, DateTime CreatedAtUtc, bool IsOverdue, int OpenPrerequisites,
    IReadOnlyList<TaskAssigneeDto> CurrentAssignees, IReadOnlyList<TaskAssigneeDto> PastAssignees, IReadOnlyList<WorkUpdateDto> WorkUpdates,
    IReadOnlyList<ProjectActivityDto> Activity, TaskRights Rights, byte[] RowVersion);

/// <summary>Create/edit input. On edit the project, module, initial status and assignee are ignored.</summary>
public sealed record TaskInput(
    int ProjectId, int ModuleId, string Title, string? Description, ProjectPriority Priority, DateOnly? StartDate, DateOnly? DueDate,
    decimal? EstimatedHours, string? Remarks, ProjectTaskStatus InitialStatus = ProjectTaskStatus.Backlog, int? AssigneeEmployeeId = null);

public sealed record TaskFormLookups(
    int ProjectId, string ProjectCode, string ProjectName, IReadOnlyList<LookupItem> Modules, IReadOnlyList<EmployeePickItem> Members);

public sealed class TaskInputValidator : AbstractValidator<TaskInput>
{
    public TaskInputValidator()
    {
        RuleFor(x => x.ProjectId).GreaterThan(0);
        RuleFor(x => x.ModuleId).GreaterThan(0).WithMessage("Select a module.");
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(4000);
        RuleFor(x => x.Remarks).MaximumLength(1000);
        RuleFor(x => x.Priority).IsInEnum();
        RuleFor(x => x.EstimatedHours).InclusiveBetween(0, 99999).When(x => x.EstimatedHours.HasValue);
        RuleFor(x => x.InitialStatus).Must(s => s is ProjectTaskStatus.Backlog or ProjectTaskStatus.ToDo)
            .WithMessage("A new task starts in Backlog or To do.");
        RuleFor(x => x.DueDate).GreaterThanOrEqualTo(x => x.StartDate!.Value)
            .When(x => x.StartDate.HasValue && x.DueDate.HasValue).WithMessage("Due date cannot be before the start date.");
    }
}

public interface IProjectTaskService
{
    Task<PagedResult<TaskListItem>> ListAsync(TaskFilter filter, CancellationToken cancellationToken = default);

    Task<Result<TaskDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default);

    Task<Result<TaskFormLookups>> GetFormLookupsAsync(int projectId, CancellationToken cancellationToken = default);

    Task<Result<int>> CreateAsync(TaskInput input, CancellationToken cancellationToken = default);

    Task<Result> UpdateAsync(int id, TaskInput input, byte[]? rowVersion, CancellationToken cancellationToken = default);

    /// <summary>Workflow step. <paramref name="note"/> is the blocker reason when blocking, otherwise an optional comment.</summary>
    Task<Result> ChangeStatusAsync(int id, ProjectTaskStatus status, string? note, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(id, status, note, overrideDependencies: false, cancellationToken);

    /// <summary>Changes the status; a manager may pass <paramref name="overrideDependencies"/> to start despite unfinished prerequisites (logged).</summary>
    Task<Result> ChangeStatusAsync(int id, ProjectTaskStatus status, string? note, bool overrideDependencies, CancellationToken cancellationToken = default);

    Task<Result> UpdateProgressAsync(int id, int percent, string? note, CancellationToken cancellationToken = default);

    Task<Result> CommentAsync(int id, string text, CancellationToken cancellationToken = default);

    Task<Result> AssignAsync(int id, int employeeId, bool isPrimary, CancellationToken cancellationToken = default);

    Task<Result> ReleaseAssignmentAsync(int id, int assignmentId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Employee task management (Phase 2, Step 5). Managers (Projects.ManageTasks or the project's manager) plan and assign tasks; assignees
/// with Projects.UpdateOwnTasks start them, report progress and blockers, submit them for review and complete them.
/// </summary>
public sealed class ProjectTaskService(
    IApplicationDbContext db,
    IProjectAccessService access,
    ICurrentUser currentUser,
    ProjectActivityWriter activity,
    IAuditService audit,
    TimeProvider clock,
    IValidator<TaskInput> validator) : IProjectTaskService
{
    private static readonly Error NotAllowed = Error.Forbidden("Task.Forbidden", "You are not allowed to change this task.");
    private static readonly Error Archived = Error.Conflict("Project.Archived", "Archived projects are read-only. Restore the project first.");

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<TaskListItem>> ListAsync(TaskFilter filter, CancellationToken cancellationToken = default)
    {
        var visible = (await access.VisibleProjectsAsync(cancellationToken)).Select(p => p.Id);
        var query = db.ProjectTasks.AsNoTracking().Where(t => visible.Contains(t.ProjectId));
        var today = Today();

        if (filter.ProjectId is { } projectId)
        {
            query = query.Where(t => t.ProjectId == projectId);
        }

        if (filter.ModuleId is { } moduleId)
        {
            query = query.Where(t => t.ModuleId == moduleId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(t => t.Status == status);
        }

        if (filter.AssigneeId is { } assignee)
        {
            query = query.Where(t => db.TaskAssignments.Any(a => a.TaskId == t.Id && a.EmployeeId == assignee && a.ReleasedOn == null));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            query = query.Where(t => t.Title.Contains(s) || t.Project!.Code.Contains(s));
        }

        if (filter.OpenOnly || filter.OverdueOnly)
        {
            query = query.Where(t => t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled);
        }

        if (filter.OverdueOnly)
        {
            query = query.Where(t => t.DueDate < today);
        }

        var page = new PageRequest(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var ordered = query
            .OrderBy(t => t.Status == ProjectTaskStatus.Completed || t.Status == ProjectTaskStatus.Cancelled)
            .ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.Id)
            .Skip(page.Skip).Take(page.SafePageSize);
        var items = await TaskListProjector.ProjectAsync(db, ordered, today, cancellationToken);
        return new PagedResult<TaskListItem>(items, page.SafePage, page.SafePageSize, total);
    }

    public async Task<Result<TaskDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var task = await db.ProjectTasks.AsNoTracking().Include(t => t.Project).Include(t => t.Module).FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (task is null)
        {
            return CommonErrors.NotFound(nameof(ProjectTask), id);
        }

        var rights = await access.GetAccessAsync(task.ProjectId, cancellationToken);
        if (!rights.CanView)
        {
            return CommonErrors.OutOfScope;
        }

        var assignments = await db.TaskAssignments.AsNoTracking().Where(a => a.TaskId == id)
            .Select(a => new TaskAssigneeDto(a.Id, a.EmployeeId, a.Employee!.EmployeeCode, a.Employee.FirstName + " " + a.Employee.LastName,
                a.Employee.Designation!.Name, a.Employee.Status, a.IsPrimary, a.AssignedOn, a.ReleasedOn))
            .ToListAsync(cancellationToken);
        var updates = await LoadWorkUpdatesAsync(db, db.EmployeeWorkUpdates.Where(w => w.TaskId == id)
            .OrderByDescending(w => w.WorkDate).ThenByDescending(w => w.Id).Take(50), cancellationToken);
        var actualHours = await db.EmployeeWorkUpdates.Where(w => w.TaskId == id).SumAsync(w => (decimal?)w.HoursSpent, cancellationToken) ?? 0m;
        var log = await db.ProjectActivities.AsNoTracking().Where(a => a.TaskId == id)
            .OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id).Take(50)
            .Select(a => new ProjectActivityDto(a.Id, a.OccurredAtUtc, a.ActorName, a.Type, a.Summary, a.Comment))
            .ToListAsync(cancellationToken);
        var createdBy = task.CreatedByEmployeeId is { } by
            ? await db.Employees.AsNoTracking().Where(e => e.Id == by).Select(e => e.FirstName + " " + e.LastName).FirstOrDefaultAsync(cancellationToken)
            : task.CreatedBy;

        var me = currentUser.EmployeeId;
        var isAssignee = me.HasValue && assignments.Any(a => a.EmployeeId == me && a.ReleasedOn is null);
        var taskRights = await RightsAsync(task, rights, isAssignee, cancellationToken);

        return new TaskDetailDto(
            task.Id, TaskKey(task.Project!.Code, task.TaskNumber), task.ProjectId, task.Project.Code, task.Project.Name, task.Project.IsArchived,
            task.ModuleId, task.Module!.Name, task.Title, task.Description, task.Priority, task.Status, task.ProgressPercent,
            task.StartDate, task.DueDate, task.StartedAtUtc, task.CompletedAtUtc, task.EstimatedHours, actualHours,
            task.BlockedReason, task.Remarks, createdBy, task.CreatedAtUtc, task.IsOverdue(Today()), (await OpenPrerequisitesAsync(task, cancellationToken)).Count,
            [.. assignments.Where(a => a.ReleasedOn is null).OrderByDescending(a => a.IsPrimary).ThenBy(a => a.EmployeeName, StringComparer.Ordinal)],
            [.. assignments.Where(a => a.ReleasedOn is not null).OrderByDescending(a => a.ReleasedOn)],
            updates, log, taskRights, task.RowVersion);
    }

    public async Task<Result<TaskFormLookups>> GetFormLookupsAsync(int projectId, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists)
        {
            return CommonErrors.NotFound(nameof(Project), projectId);
        }

        if (!rights.CanManageTasks)
        {
            return NotAllowed;
        }

        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => new { p.Code, p.Name }).FirstAsync(cancellationToken);
        var modules = await db.ProjectModules.AsNoTracking()
            .Where(m => m.ProjectId == projectId && m.Status != ModuleStatus.Completed && m.Status != ModuleStatus.Cancelled)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name).Select(m => new LookupItem(m.Id, m.Name)).ToListAsync(cancellationToken);
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(pm => pm.ProjectId == projectId && pm.ReleasedOn == null)
            .Where(pm => pm.Employee!.Status == EmploymentStatus.Active || pm.Employee.Status == EmploymentStatus.Probation
                || pm.Employee.Status == EmploymentStatus.Notice)
            .OrderBy(pm => pm.Employee!.FirstName).ThenBy(pm => pm.Employee!.LastName)
            .Select(pm => new EmployeePickItem(pm.EmployeeId, pm.Employee!.EmployeeCode, pm.Employee.FirstName + " " + pm.Employee.LastName,
                pm.Employee.Department!.Name, pm.Employee.Designation!.Name))
            .ToListAsync(cancellationToken);
        return new TaskFormLookups(projectId, project.Code, project.Name, modules, members);
    }

    // ---------------------------------------------------------------- planning (managers)

    public async Task<Result<int>> CreateAsync(TaskInput input, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(input.ProjectId, cancellationToken);
        if (!rights.Exists)
        {
            return CommonErrors.NotFound(nameof(Project), input.ProjectId);
        }

        if (!rights.CanManageTasks)
        {
            return NotAllowed;
        }

        if (await validator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var project = await db.Projects.FirstAsync(p => p.Id == input.ProjectId, cancellationToken);
        if (project.IsArchived)
        {
            return Archived;
        }

        if (!project.IsActive)
        {
            return Error.Conflict("Project.Inactive", "Activate the project before adding tasks.");
        }

        var module = await db.ProjectModules.FirstOrDefaultAsync(m => m.Id == input.ModuleId && m.ProjectId == input.ProjectId, cancellationToken);
        if (module is null)
        {
            return Error.Validation("Task.Module", "Select a module of this project.");
        }

        if (module.IsClosed)
        {
            return Error.Conflict("Task.ModuleClosed", "The module is completed or cancelled. Reopen it before adding tasks.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        ProjectTask task;
        try
        {
            task = new ProjectTask(project.Id, module.Id, project.AllocateTaskNumber(), input.Title, input.Description, input.Priority,
                input.StartDate, input.DueDate, input.EstimatedHours, currentUser.EmployeeId);
            task.Update(input.Title, input.Description, input.Priority, input.StartDate, input.DueDate, input.EstimatedHours, input.Remarks);
            if (input.InitialStatus == ProjectTaskStatus.ToDo)
            {
                task.ChangeStatus(ProjectTaskStatus.ToDo, now);
            }
        }
        catch (DomainException ex)
        {
            return Error.Validation("Task.Invalid", ex.Message);
        }

        try
        {
            return await CreateCoreAsync(project, module, task, input.AssigneeEmployeeId, cancellationToken);
        }
        catch (TaskAssignmentException ex)
        {
            return ex.Error;
        }
    }

    private Task<Result<int>> CreateCoreAsync(Project project, ProjectModule module, ProjectTask task, int? assigneeEmployeeId,
        CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<Result<int>>(async ct =>
        {
            db.ProjectTasks.Add(task);
            var saved = await SaveAsync(ct);
            if (saved.IsFailure)
            {
                return saved.Error;
            }

            var key = TaskKey(project.Code, task.TaskNumber);
            await activity.AddAsync(project.Id, ProjectActivityType.TaskCreated, $"Task {key} \"{task.Title}\" created in {module.Name}",
                newValues: Snapshot(task), moduleId: module.Id, taskId: task.Id, cancellationToken: ct);
            audit.Add("Project.TaskCreated", nameof(ProjectTask), Id(task.Id), newValues: Snapshot(task));
            if (assigneeEmployeeId is { } assignee)
            {
                if (await AssignCoreAsync(task, project.Code, assignee, isPrimary: true, ct) is { } assignError)
                {
                    throw new TaskAssignmentException(assignError);
                }
            }

            saved = await SaveAsync(ct);
            return saved.IsSuccess ? task.Id : saved.Error;
        }, cancellationToken);

    public async Task<Result> UpdateAsync(int id, TaskInput input, byte[]? rowVersion, CancellationToken cancellationToken = default)
    {
        var (task, rights, error) = await LoadAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!rights!.CanManageTasks)
        {
            return NotAllowed;
        }

        if (await validator.ValidateToErrorAsync(input with { ProjectId = task!.ProjectId, ModuleId = task.ModuleId, InitialStatus = ProjectTaskStatus.Backlog },
                cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (rowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(task).Property(e => e.RowVersion).OriginalValue = rowVersion;
        }

        var before = Snapshot(task);
        try
        {
            task.Update(input.Title, input.Description, input.Priority, input.StartDate, input.DueDate, input.EstimatedHours, input.Remarks);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Task.Invalid", ex.Message);
        }

        await activity.AddAsync(task.ProjectId, ProjectActivityType.TaskUpdated, $"Task {await KeyAsync(task, cancellationToken)} updated",
            before, Snapshot(task), task.ModuleId, task.Id, cancellationToken: cancellationToken);
        audit.Add("Project.TaskUpdated", nameof(ProjectTask), Id(id), before, Snapshot(task));
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- workflow (managers and assignees)

    public async Task<Result> ChangeStatusAsync(int id, ProjectTaskStatus status, string? note, bool overrideDependencies,
        CancellationToken cancellationToken = default)
    {
        var (task, rights, error) = await LoadAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var isAssignee = await IsAssigneeAsync(id, cancellationToken);
        var taskRights = await RightsAsync(task!, rights!, isAssignee, cancellationToken);
        if (task!.Status == status && status != ProjectTaskStatus.Blocked)
        {
            return Result.Success();
        }

        if (!Enum.IsDefined(status) || !(taskRights.AllowedStatuses.Contains(status) || (status == ProjectTaskStatus.Blocked && task.Status == status
                && (taskRights.CanManage || isAssignee))))
        {
            return ProjectTask.CanMove(task.Status, status) ? NotAllowed
                : Error.Validation("Task.Transition", $"A task cannot move from {Label(task.Status)} to {Label(status)}.");
        }

        if (status == ProjectTaskStatus.Blocked && string.IsNullOrWhiteSpace(note))
        {
            return Error.Validation("Task.BlockedReason", "Describe what is blocking the task.");
        }

        // Approved prerequisites (tasks, and modules the task's module depends on) must be finished before work starts.
        // A manager (project manager or ManageTasks) may override explicitly; the override is logged.
        var open = task.WouldStart(status) ? await OpenPrerequisitesAsync(task, cancellationToken) : [];
        var openPrerequisites = open.Count;
        if (openPrerequisites > 0 && !(taskRights.CanManage && overrideDependencies))
        {
            var list = string.Join(", ", open.Take(5)) + (open.Count > 5 ? $" and {open.Count - 5} more" : string.Empty);
            return Error.Conflict("Task.DependenciesIncomplete", taskRights.CanManage
                ? $"This task waits for unfinished prerequisites: {list}. Tick \"Override dependencies\" to start it anyway (the override is logged)."
                : $"This task waits for unfinished prerequisites: {list}. Ask the project manager if work must start now.");
        }

        var old = task.Status;
        try
        {
            task.ChangeStatus(status, clock.GetUtcNow().UtcDateTime, status == ProjectTaskStatus.Blocked ? note : null);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Task.Invalid", ex.Message);
        }

        var key = await KeyAsync(task, cancellationToken);
        var summary = status == ProjectTaskStatus.Blocked
            ? $"Blocker reported on {key}"
            : $"{key} moved from {Label(old)} to {Label(status)}{(openPrerequisites > 0 ? " (prerequisite check overridden)" : string.Empty)}";
        await activity.AddAsync(task.ProjectId, status == ProjectTaskStatus.Blocked ? ProjectActivityType.BlockerReported : ProjectActivityType.TaskStatusChanged,
            summary, new { Status = old }, new { Status = status, task.ProgressPercent, task.BlockedReason, OverriddenPrerequisites = openPrerequisites },
            task.ModuleId, task.Id, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), cancellationToken);
        audit.Add("Project.TaskStatusChanged", nameof(ProjectTask), Id(id), new { Status = old }, new { Status = status, OverriddenPrerequisites = openPrerequisites });
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> UpdateProgressAsync(int id, int percent, string? note, CancellationToken cancellationToken = default)
    {
        var (task, rights, error) = await LoadAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var isAssignee = await IsAssigneeAsync(id, cancellationToken);
        if (!(await RightsAsync(task!, rights!, isAssignee, cancellationToken)).CanUpdateProgress)
        {
            return NotAllowed;
        }

        if (percent > 0 && task!.WouldStart(ProjectTaskStatus.InProgress) && task.Status != ProjectTaskStatus.Blocked
            && await OpenPrerequisitesAsync(task, cancellationToken) is { Count: > 0 } open)
        {
            // Progress would start the task: same rule as starting it. Managers start it first with an explicit override.
            return Error.Conflict("Task.DependenciesIncomplete",
                $"This task waits for unfinished prerequisites: {string.Join(", ", open.Take(5))}. It cannot be started yet.");
        }

        var old = task!.ProgressPercent;
        var oldStatus = task.Status;
        try
        {
            task.UpdateProgress(percent, clock.GetUtcNow().UtcDateTime);
        }
        catch (DomainException ex)
        {
            return Error.Validation("Task.Progress", ex.Message);
        }

        await activity.AddAsync(task.ProjectId, ProjectActivityType.ProgressUpdated,
            $"{await KeyAsync(task, cancellationToken)} progress {old}% → {percent}%{(oldStatus != task.Status ? " (started)" : string.Empty)}",
            new { ProgressPercent = old, Status = oldStatus }, new { task.ProgressPercent, task.Status }, task.ModuleId, task.Id,
            string.IsNullOrWhiteSpace(note) ? null : note.Trim(), cancellationToken);
        return await SaveAsync(cancellationToken);
    }

    public async Task<Result> CommentAsync(int id, string text, CancellationToken cancellationToken = default)
    {
        var (task, rights, error) = await LoadAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > 2000)
        {
            return Error.Validation("Task.Comment", "Write a comment of up to 2000 characters.");
        }

        var isAssignee = await IsAssigneeAsync(id, cancellationToken);
        if (!(await RightsAsync(task!, rights!, isAssignee, cancellationToken)).CanComment)
        {
            return NotAllowed;
        }

        await activity.AddAsync(task!.ProjectId, ProjectActivityType.Comment, $"Comment on {await KeyAsync(task, cancellationToken)}",
            moduleId: task.ModuleId, taskId: task.Id, comment: text.Trim(), cancellationToken: cancellationToken);
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- assignment (managers)

    public async Task<Result> AssignAsync(int id, int employeeId, bool isPrimary, CancellationToken cancellationToken = default)
    {
        var (task, rights, error) = await LoadAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!rights!.CanManageTasks)
        {
            return NotAllowed;
        }

        if (task!.IsClosed)
        {
            return Error.Conflict("Task.Closed", "Reopen the task before changing its assignees.");
        }

        var code = await db.Projects.Where(p => p.Id == task.ProjectId).Select(p => p.Code).FirstAsync(cancellationToken);
        try
        {
            return await db.ExecuteInTransactionAsync<Result>(async ct =>
            {
                if (await AssignCoreAsync(task, code, employeeId, isPrimary, ct) is { } assignError)
                {
                    throw new TaskAssignmentException(assignError);
                }

                return await SaveAsync(ct);
            }, cancellationToken);
        }
        catch (TaskAssignmentException ex)
        {
            return ex.Error;
        }
    }

    public async Task<Result> ReleaseAssignmentAsync(int id, int assignmentId, CancellationToken cancellationToken = default)
    {
        var (task, rights, error) = await LoadAsync(id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!rights!.CanManageTasks)
        {
            return NotAllowed;
        }

        var assignment = await db.TaskAssignments.Include(a => a.Employee).FirstOrDefaultAsync(a => a.Id == assignmentId && a.TaskId == id, cancellationToken);
        if (assignment is null || !assignment.IsCurrent)
        {
            return CommonErrors.NotFound(nameof(TaskAssignment), assignmentId);
        }

        assignment.Release(Today());
        await activity.AddAsync(task!.ProjectId, ProjectActivityType.TaskUnassigned,
            $"{assignment.Employee?.FullName} unassigned from {await KeyAsync(task, cancellationToken)}",
            new { assignment.EmployeeId, assignment.IsPrimary }, new { assignment.ReleasedOn }, task.ModuleId, task.Id, cancellationToken: cancellationToken);
        audit.Add("Project.TaskUnassigned", nameof(ProjectTask), Id(id), newValues: new { assignment.EmployeeId });
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>
    /// Adds (or re-flags) an assignee. The employee must be a current project member; if not yet in the task's module they are added to it
    /// (logged). Only one current primary assignee: making someone primary demotes the previous one, saved first because of the unique index.
    /// </summary>
    private async Task<Error?> AssignCoreAsync(ProjectTask task, string projectCode, int employeeId, bool isPrimary, CancellationToken ct)
    {
        var member = await db.ProjectMembers.AsNoTracking()
            .Where(pm => pm.ProjectId == task.ProjectId && pm.EmployeeId == employeeId && pm.ReleasedOn == null)
            .Select(pm => new { pm.AssignedOn, pm.Employee!.Status, Name = pm.Employee.FirstName + " " + pm.Employee.LastName })
            .FirstOrDefaultAsync(ct);
        if (member is null)
        {
            return Error.Validation("Task.NotProjectMember", "Only current members of this project can be assigned. Add the employee to the project first.");
        }

        if (member.Status is not (EmploymentStatus.Active or EmploymentStatus.Probation or EmploymentStatus.Notice))
        {
            return Error.Validation("Task.EmployeeNotAssignable", "Only active, probation or notice-period employees can be assigned.");
        }

        var key = TaskKey(projectCode, task.TaskNumber);
        var today = Today();
        var current = await db.TaskAssignments.Where(a => a.TaskId == task.Id && a.ReleasedOn == null).ToListAsync(ct);
        var existing = current.FirstOrDefault(a => a.EmployeeId == employeeId);
        if (existing is not null && (!isPrimary || existing.IsPrimary))
        {
            return Error.Conflict("Task.AlreadyAssigned", $"{member.Name} is already assigned to {key}.");
        }

        if (isPrimary)
        {
            foreach (var other in current.Where(a => a.IsPrimary && a.EmployeeId != employeeId))
            {
                other.SetPrimary(false);
            }

            await db.SaveChangesAsync(ct);
        }

        if (existing is not null)
        {
            existing.SetPrimary(true);
            await activity.AddAsync(task.ProjectId, ProjectActivityType.TaskAssigned, $"{member.Name} is now the primary assignee of {key}",
                newValues: new { EmployeeId = employeeId, IsPrimary = true }, moduleId: task.ModuleId, taskId: task.Id, cancellationToken: ct);
            return null;
        }

        if (!await db.ModuleMembers.AnyAsync(mm => mm.ModuleId == task.ModuleId && mm.EmployeeId == employeeId && mm.ReleasedOn == null, ct))
        {
            var moduleName = await db.ProjectModules.Where(m => m.Id == task.ModuleId).Select(m => m.Name).FirstAsync(ct);
            db.ModuleMembers.Add(new ModuleMember(task.ModuleId, employeeId, $"Task {key}", false, today < member.AssignedOn ? member.AssignedOn : today));
            await activity.AddAsync(task.ProjectId, ProjectActivityType.ModuleMemberAdded,
                $"{member.Name} added to module \"{moduleName}\" (assigned to {key})", newValues: new { EmployeeId = employeeId },
                moduleId: task.ModuleId, cancellationToken: ct);
        }

        db.TaskAssignments.Add(new TaskAssignment(task.Id, employeeId, isPrimary || current.Count == 0, today < member.AssignedOn ? member.AssignedOn : today));
        await activity.AddAsync(task.ProjectId, ProjectActivityType.TaskAssigned,
            $"{member.Name} assigned to {key}{(isPrimary || current.Count == 0 ? " (primary)" : string.Empty)}",
            newValues: new { EmployeeId = employeeId, IsPrimary = isPrimary || current.Count == 0 }, moduleId: task.ModuleId, taskId: task.Id, cancellationToken: ct);
        audit.Add("Project.TaskAssigned", nameof(ProjectTask), Id(task.Id), newValues: new { EmployeeId = employeeId, IsPrimary = isPrimary });
        return null;
    }

    private async Task<TaskRights> RightsAsync(ProjectTask task, ProjectAccess rights, bool isAssignee, CancellationToken cancellationToken)
    {
        var archived = await db.Projects.AnyAsync(p => p.Id == task.ProjectId && p.IsArchived, cancellationToken);
        if (archived || !rights.CanView)
        {
            return new TaskRights(false, isAssignee, false, false, []);
        }

        var perms = await access.GetPermissionsAsync(cancellationToken);
        var manage = rights.CanManageTasks;
        var own = isAssignee && perms.Contains(Authorization.Permissions.Projects.UpdateOwnTasks);
        IEnumerable<ProjectTaskStatus> allowed = ProjectTask.NextStatuses(task.Status);
        if (!manage)
        {
            // Assignees work the task; planning moves (backlog, cancel, reopen) stay with managers.
            allowed = own && !task.IsClosed
                ? allowed.Where(s => s is ProjectTaskStatus.InProgress or ProjectTaskStatus.UnderReview or ProjectTaskStatus.Blocked or ProjectTaskStatus.Completed)
                : [];
        }

        return new TaskRights(manage, isAssignee, !task.IsClosed && (manage || own), manage || own || rights.IsMember, [.. allowed]);
    }

    /// <summary>Unfinished Approved prerequisites: prerequisite tasks, and prerequisite modules of the task's module (labels for messages).</summary>
    internal async Task<List<string>> OpenPrerequisitesAsync(ProjectTask task, CancellationToken cancellationToken)
    {
        var code = await db.Projects.Where(p => p.Id == task.ProjectId).Select(p => p.Code).FirstAsync(cancellationToken);
        var tasks = await db.TaskDependencies.Where(d => d.TaskId == task.Id && d.Status == DependencyStatus.Approved)
            .Join(db.ProjectTasks, d => d.DependsOnTaskId, t => t.Id, (d, t) => t)
            .Where(t => t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled)
            .Select(t => new { t.TaskNumber, t.Title }).ToListAsync(cancellationToken);
        var modules = await db.ModuleDependencies.Where(d => d.ModuleId == task.ModuleId && d.Status == DependencyStatus.Approved)
            .Join(db.ProjectModules, d => d.DependsOnModuleId, m => m.Id, (d, m) => m)
            .Where(m => m.Status != ModuleStatus.Completed && m.Status != ModuleStatus.Cancelled)
            .Select(m => m.Name).ToListAsync(cancellationToken);
        return [.. tasks.Select(t => TaskKey(code, t.TaskNumber) + " " + t.Title), .. modules.Select(m => $"module \"{m}\"")];
    }

    private async Task<(ProjectTask? Task, ProjectAccess? Access, Error? Error)> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var task = await db.ProjectTasks.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (task is null)
        {
            return (null, null, CommonErrors.NotFound(nameof(ProjectTask), id));
        }

        var rights = await access.GetAccessAsync(task.ProjectId, cancellationToken);
        if (!rights.CanView)
        {
            return (null, null, CommonErrors.OutOfScope);
        }

        return await db.Projects.AnyAsync(p => p.Id == task.ProjectId && p.IsArchived, cancellationToken) ? (null, null, Archived) : (task, rights, null);
    }

    private Task<bool> IsAssigneeAsync(int taskId, CancellationToken cancellationToken) =>
        currentUser.EmployeeId is { } me
            ? db.TaskAssignments.AnyAsync(a => a.TaskId == taskId && a.EmployeeId == me && a.ReleasedOn == null, cancellationToken)
            : Task.FromResult(false);

    private async Task<string> KeyAsync(ProjectTask task, CancellationToken cancellationToken) =>
        TaskKey(await db.Projects.Where(p => p.Id == task.ProjectId).Select(p => p.Code).FirstAsync(cancellationToken), task.TaskNumber);

    /// <summary>Loads work updates (already filtered, ordered and limited by the caller) with project, module and task names.</summary>
    internal static async Task<IReadOnlyList<WorkUpdateDto>> LoadWorkUpdatesAsync(IApplicationDbContext db, IQueryable<EmployeeWorkUpdate> source,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from w in source.AsNoTracking()
            join e in db.Employees on w.EmployeeId equals e.Id
            join p in db.Projects on w.ProjectId equals p.Id
            join m in db.ProjectModules on w.ModuleId equals (int?)m.Id into ms
            from m in ms.DefaultIfEmpty()
            join t in db.ProjectTasks on w.TaskId equals (int?)t.Id into ts
            from t in ts.DefaultIfEmpty()
            select new
            {
                w.Id, w.WorkDate, w.EmployeeId, e.FirstName, e.LastName, w.ProjectId, p.Code, ModuleName = m == null ? null : m.Name, w.TaskId,
                TaskNumber = t == null ? (int?)null : t.TaskNumber, w.HoursSpent, w.Summary, w.Blockers, w.ProgressAfter, w.CreatedAtUtc,
            }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new WorkUpdateDto(r.Id, r.WorkDate, r.EmployeeId, r.FirstName + " " + r.LastName, r.ProjectId, r.Code, r.ModuleName,
            r.TaskId, r.TaskNumber is { } n ? TaskKey(r.Code, n) : null, r.HoursSpent, r.Summary, r.Blockers, r.ProgressAfter, r.CreatedAtUtc))];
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
            return Error.Conflict("Task.SaveConflict", "The change conflicts with existing data (for example a duplicate assignment).");
        }
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    public static string TaskKey(string projectCode, int taskNumber) => $"{projectCode}-{taskNumber.ToString(CultureInfo.InvariantCulture)}";

    private static object Snapshot(ProjectTask t) => new
    {
        t.Title, t.Priority, t.Status, t.StartDate, t.DueDate, t.EstimatedHours, t.Remarks,
    };

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static string Label(ProjectTaskStatus status) => ProjectLabels.Of(status);

    /// <summary>Carries an assignment error out of a transaction so the whole create is rolled back.</summary>
    private sealed class TaskAssignmentException(Error error) : Exception(error.Message)
    {
        public Error Error { get; } = error;
    }
}

/// <summary>Projects a task query into list items with their current assignees (primary first).</summary>
internal static class TaskListProjector
{
    public static async Task<IReadOnlyList<TaskListItem>> ProjectAsync(IApplicationDbContext db, IQueryable<ProjectTask> query, DateOnly today,
        CancellationToken cancellationToken)
    {
        var rows = await query.Select(t => new
        {
            t.Id, t.ProjectId, t.Project!.Code, t.ModuleId, ModuleName = t.Module!.Name, t.TaskNumber, t.Title, t.Priority, t.Status,
            t.ProgressPercent, t.StartDate, t.DueDate, t.BlockedReason,
        }).ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();
        var assignees = await db.TaskAssignments.AsNoTracking().Where(a => ids.Contains(a.TaskId) && a.ReleasedOn == null)
            .OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Employee!.FirstName)
            .Select(a => new { a.TaskId, Name = a.Employee!.FirstName + " " + a.Employee.LastName })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(r => new TaskListItem(
            r.Id, r.ProjectId, r.Code, r.ModuleId, r.ModuleName, ProjectTaskService.TaskKey(r.Code, r.TaskNumber), r.Title, r.Priority, r.Status,
            r.ProgressPercent, r.StartDate, r.DueDate, r.DueDate < today && r.Status is not (ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled),
            r.BlockedReason, [.. assignees.Where(a => a.TaskId == r.Id).Select(a => a.Name)]))];
    }
}
