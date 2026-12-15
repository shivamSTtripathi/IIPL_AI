using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Common;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Projects;

/// <summary>A daily, self-reported work entry. Hours are the employee's own figure and are never taken from attendance.</summary>
public sealed record WorkUpdateInput(
    DateOnly? WorkDate, int ProjectId, int? ModuleId, int? TaskId, decimal HoursSpent, string Summary, string? Blockers, int? ProgressAfter);

public sealed record MyProjectItem(int ProjectId, string Code, string Name, ProjectStatus Status, ProjectMemberRole Role, string? Responsibility,
    bool IsActive);

public sealed record MyModuleItem(int ProjectId, string ProjectCode, int ModuleId, string Name, ModuleStatus Status, bool IsModuleLead,
    string? Responsibility, DateOnly? DueDate);

public sealed record MyPastProjectItem(string Code, string Name, ProjectMemberRole Role, DateOnly AssignedOn, DateOnly? ReleasedOn);

public sealed record MyWorkDto(
    bool HasEmployeeProfile, string? EmployeeName, IReadOnlyList<MyProjectItem> Projects, IReadOnlyList<MyPastProjectItem> PastProjects,
    IReadOnlyList<MyModuleItem> Modules, IReadOnlyList<TaskListItem> OpenTasks, IReadOnlyList<TaskListItem> RecentlyCompleted,
    IReadOnlyList<TaskListItem> UpcomingDeadlines, int OverdueCount, IReadOnlyList<WorkUpdateDto> RecentUpdates, decimal HoursToday,
    decimal HoursThisWeek, DateOnly Today);

public sealed class WorkUpdateInputValidator : AbstractValidator<WorkUpdateInput>
{
    public WorkUpdateInputValidator()
    {
        RuleFor(x => x.ProjectId).GreaterThan(0).WithMessage("Select a project.");
        RuleFor(x => x.HoursSpent).GreaterThan(0).LessThanOrEqualTo(EmployeeWorkUpdate.MaxHoursPerDay)
            .WithMessage("Hours must be more than 0 and at most 24.");
        RuleFor(x => x.Summary).NotEmpty().WithMessage("Describe the work done.").MaximumLength(2000);
        RuleFor(x => x.Blockers).MaximumLength(1000);
        RuleFor(x => x.ProgressAfter).InclusiveBetween(0, 100).When(x => x.ProgressAfter.HasValue);
    }
}

public interface IWorkUpdateService
{
    /// <summary>The signed-in employee's projects, modules, tasks, deadlines and recent work.</summary>
    Task<MyWorkDto> GetMyWorkAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WorkUpdateDto>> ListMineAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    Task<Result<int>> SubmitAsync(WorkUpdateInput input, CancellationToken cancellationToken = default);
}

/// <summary>Daily work updates (Phase 2, Step 5). Separate from attendance: nothing here reads or writes attendance data.</summary>
public sealed class WorkUpdateService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IProjectAccessService access,
    IProjectTaskService tasks,
    ProjectActivityWriter activity,
    TimeProvider clock,
    IValidator<WorkUpdateInput> validator) : IWorkUpdateService
{
    /// <summary>How far back an employee may record work.</summary>
    public const int MaxDaysBack = 14;

    private static readonly Error NoEmployee = Error.Forbidden("WorkUpdate.NoEmployee", "Your account is not linked to an employee profile.");

    public async Task<MyWorkDto> GetMyWorkAsync(CancellationToken cancellationToken = default)
    {
        var today = Today();
        if (currentUser.EmployeeId is not { } me)
        {
            return new MyWorkDto(false, null, [], [], [], [], [], [], 0, [], 0, 0, today);
        }

        var name = await db.Employees.AsNoTracking().Where(e => e.Id == me).Select(e => e.FirstName + " " + e.LastName).FirstOrDefaultAsync(cancellationToken);
        var memberships = await db.ProjectMembers.AsNoTracking().Where(m => m.EmployeeId == me && !m.Project!.IsArchived)
            .OrderBy(m => m.Project!.Name)
            .Select(m => new { m.ProjectId, m.Project!.Code, m.Project.Name, m.Project.Status, m.Role, m.Responsibility, m.Project.IsActive, m.AssignedOn, m.ReleasedOn })
            .ToListAsync(cancellationToken);
        var modules = await db.ModuleMembers.AsNoTracking().Where(mm => mm.EmployeeId == me && mm.ReleasedOn == null && !mm.Module!.Project!.IsArchived)
            .OrderBy(mm => mm.Module!.Project!.Code).ThenBy(mm => mm.Module!.SortOrder)
            .Select(mm => new MyModuleItem(mm.Module!.ProjectId, mm.Module.Project!.Code, mm.ModuleId, mm.Module.Name, mm.Module.Status, mm.IsModuleLead,
                mm.Responsibility, mm.Module.DueDate))
            .ToListAsync(cancellationToken);

        var mine = db.ProjectTasks.AsNoTracking()
            .Where(t => !t.Project!.IsArchived && db.TaskAssignments.Any(a => a.TaskId == t.Id && a.EmployeeId == me && a.ReleasedOn == null));
        var open = await TaskListProjector.ProjectAsync(db,
            mine.Where(t => t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled)
                .OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.Id).Take(100), today, cancellationToken);
        var done = await TaskListProjector.ProjectAsync(db,
            mine.Where(t => t.Status == ProjectTaskStatus.Completed).OrderByDescending(t => t.CompletedAtUtc).Take(10), today, cancellationToken);

        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var hours = await db.EmployeeWorkUpdates.AsNoTracking().Where(w => w.EmployeeId == me && w.WorkDate >= weekStart && w.WorkDate <= today)
            .Select(w => new { w.WorkDate, w.HoursSpent }).ToListAsync(cancellationToken);
        var recent = await ProjectTaskService.LoadWorkUpdatesAsync(db, db.EmployeeWorkUpdates.Where(w => w.EmployeeId == me)
            .OrderByDescending(w => w.WorkDate).ThenByDescending(w => w.Id).Take(15), cancellationToken);

        return new MyWorkDto(
            true, name,
            [.. memberships.Where(m => m.ReleasedOn is null).Select(m => new MyProjectItem(m.ProjectId, m.Code, m.Name, m.Status, m.Role, m.Responsibility, m.IsActive))],
            [.. memberships.Where(m => m.ReleasedOn is not null).OrderByDescending(m => m.ReleasedOn)
                .Select(m => new MyPastProjectItem(m.Code, m.Name, m.Role, m.AssignedOn, m.ReleasedOn))],
            modules, open, done,
            [.. open.Where(t => t.DueDate is { } d && d >= today && d <= today.AddDays(7))],
            open.Count(t => t.IsOverdue), recent,
            hours.Where(h => h.WorkDate == today).Sum(h => h.HoursSpent), hours.Sum(h => h.HoursSpent), today);
    }

    public async Task<IReadOnlyList<WorkUpdateDto>> ListMineAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } me)
        {
            return [];
        }

        if (to < from)
        {
            (from, to) = (to, from);
        }

        if (to.DayNumber - from.DayNumber > 366)
        {
            from = to.AddDays(-366);
        }

        return await ProjectTaskService.LoadWorkUpdatesAsync(db, db.EmployeeWorkUpdates
            .Where(w => w.EmployeeId == me && w.WorkDate >= from && w.WorkDate <= to)
            .OrderByDescending(w => w.WorkDate).ThenByDescending(w => w.Id).Take(2000), cancellationToken);
    }

    public async Task<Result<int>> SubmitAsync(WorkUpdateInput input, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } me)
        {
            return NoEmployee;
        }

        var perms = await access.GetPermissionsAsync(cancellationToken);
        if (!perms.Contains(Authorization.Permissions.Projects.UpdateOwnTasks))
        {
            return Error.Forbidden("WorkUpdate.Forbidden", "You are not allowed to submit work updates.");
        }

        if (await validator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var today = Today();
        var date = input.WorkDate ?? today;
        if (date > today || date < today.AddDays(-MaxDaysBack))
        {
            return Error.Validation("WorkUpdate.Date", $"Work can be recorded for today or up to {MaxDaysBack} days back.");
        }

        var project = await db.Projects.AsNoTracking().Where(p => p.Id == input.ProjectId).Select(p => new { p.Id, p.Code, p.IsArchived, p.ProjectManagerEmployeeId })
            .FirstOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return CommonErrors.NotFound(nameof(Project), input.ProjectId);
        }

        var isMember = project.ProjectManagerEmployeeId == me
            || await db.ProjectMembers.AnyAsync(m => m.ProjectId == project.Id && m.EmployeeId == me && m.ReleasedOn == null, cancellationToken);
        if (!isMember || project.IsArchived)
        {
            return Error.Validation("WorkUpdate.Project", "You can record work only on active projects you are assigned to.");
        }

        var moduleId = input.ModuleId;
        ProjectTask? task = null;
        if (input.TaskId is { } taskId)
        {
            task = await db.ProjectTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.ProjectId == project.Id, cancellationToken);
            if (task is null || !await db.TaskAssignments.AnyAsync(a => a.TaskId == taskId && a.EmployeeId == me && a.ReleasedOn == null, cancellationToken))
            {
                return Error.Validation("WorkUpdate.Task", "Select one of your own tasks in this project.");
            }

            moduleId = task.ModuleId;
        }
        else if (moduleId is { } m && !await db.ProjectModules.AnyAsync(x => x.Id == m && x.ProjectId == project.Id, cancellationToken))
        {
            return Error.Validation("WorkUpdate.Module", "Select a module of this project.");
        }

        var dayTotal = await db.EmployeeWorkUpdates.Where(w => w.EmployeeId == me && w.WorkDate == date).SumAsync(w => (decimal?)w.HoursSpent, cancellationToken) ?? 0m;
        if (dayTotal + input.HoursSpent > EmployeeWorkUpdate.MaxHoursPerDay)
        {
            return Error.Validation("WorkUpdate.DailyLimit",
                $"You have already recorded {dayTotal:0.##} h for {date:dd-MM-yyyy}. A day cannot exceed {EmployeeWorkUpdate.MaxHoursPerDay:0} hours.");
        }

        if (input.ProgressAfter is not null && (task is null || task.IsClosed))
        {
            return Error.Validation("WorkUpdate.Progress", "Progress can be reported only for one of your open tasks.");
        }

        EmployeeWorkUpdate update;
        try
        {
            update = new EmployeeWorkUpdate(me, date, project.Id, moduleId, task?.Id, input.HoursSpent, input.Summary, input.Blockers,
                input.ProgressAfter is { } p ? (byte)p : null);
        }
        catch (DomainException ex)
        {
            return Error.Validation("WorkUpdate.Invalid", ex.Message);
        }

        db.EmployeeWorkUpdates.Add(update);
        var key = task is null ? null : ProjectTaskService.TaskKey(project.Code, task.TaskNumber);
        await activity.AddAsync(project.Id, ProjectActivityType.WorkUpdateSubmitted,
            $"Work update: {input.HoursSpent:0.##} h on {date:dd-MM-yyyy}{(key is null ? string.Empty : " for " + key)}",
            newValues: new { WorkDate = date, input.HoursSpent, input.ProgressAfter }, moduleId: moduleId, taskId: task?.Id,
            comment: input.Summary.Trim(), cancellationToken: cancellationToken);
        if (!string.IsNullOrWhiteSpace(input.Blockers))
        {
            await activity.AddAsync(project.Id, ProjectActivityType.BlockerReported, $"Blocker noted in a work update{(key is null ? string.Empty : " for " + key)}",
                moduleId: moduleId, taskId: task?.Id, comment: input.Blockers.Trim(), cancellationToken: cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);

        // Progress goes through the task workflow so its rules (and the prerequisite check) apply.
        if (input.ProgressAfter is { } progress && task!.ProgressPercent != progress)
        {
            var progressResult = await tasks.UpdateProgressAsync(task.Id, progress, null, cancellationToken);
            if (progressResult.IsFailure)
            {
                return Error.Conflict("WorkUpdate.ProgressNotSaved",
                    $"The work update was saved, but the task progress was not changed: {progressResult.Error.Message}");
            }
        }

        return update.Id;
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
}
