using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Projects;
using IIPL.Domain.Common;
using IIPL.Domain.Projects;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.Dependencies;

public enum DependencyKind
{
    Module = 1,
    Task = 2,
}

/// <summary>One dependency: <c>Dependent</c> cannot start until <c>Prerequisite</c> is completed.</summary>
public sealed record DependencyRow(
    int Id, DependencyKind Kind, int DependentId, string DependentLabel, string DependentStatus, int PrerequisiteId, string PrerequisiteLabel,
    string PrerequisiteStatus, bool PrerequisiteDone, DependencyStatus Status, string? Note, string? RequestedBy, string? DecidedBy,
    DateTime CreatedAtUtc, bool IsBlocking, bool CanDecide, bool CanRemove);

public sealed record DependencyOption(int Id, string Label, int ModuleId);

public sealed record ProjectDependenciesDto(
    int ProjectId, string Code, string Name, bool IsArchived, bool CanManage, bool CanPropose,
    IReadOnlyList<DependencyRow> ModuleDependencies, IReadOnlyList<DependencyRow> TaskDependencies,
    IReadOnlyList<DependencyOption> Modules, IReadOnlyList<DependencyOption> Tasks, IReadOnlyList<DependencyOption> MyTasks);

/// <summary>Dependencies of one module or task, for its detail page.</summary>
public sealed record ItemDependenciesDto(
    DependencyKind Kind, int ItemId, IReadOnlyList<DependencyRow> Prerequisites, IReadOnlyList<DependencyRow> Dependents, bool CanManage,
    bool CanPropose, IReadOnlyList<DependencyOption> Candidates)
{
    public int OpenApprovedPrerequisites => Prerequisites.Count(p => p.Status == DependencyStatus.Approved && !p.PrerequisiteDone);
}

public sealed record DependencyOverviewItem(int ProjectId, string Code, string Name, ProjectStatus Status, int Approved, int Proposed, int Blocking);

public sealed record DependencyInput(DependencyKind Kind, int DependentId, int PrerequisiteId, string? Note);

public interface IDependencyService
{
    /// <summary>Projects whose dependencies the caller may view, with dependency counts.</summary>
    Task<IReadOnlyList<DependencyOverviewItem>> OverviewAsync(CancellationToken cancellationToken = default);

    Task<Result<ProjectDependenciesDto>> ListAsync(int projectId, CancellationToken cancellationToken = default);

    Task<Result<ItemDependenciesDto>> ForModuleAsync(int projectId, int moduleId, CancellationToken cancellationToken = default);

    Task<Result<ItemDependenciesDto>> ForTaskAsync(int taskId, CancellationToken cancellationToken = default);

    /// <summary>Adds a dependency: Approved for Projects.ManageDependencies or the project manager; Proposed for an assignee's own task.</summary>
    Task<Result<int>> AddAsync(int projectId, DependencyInput input, CancellationToken cancellationToken = default);

    Task<Result> ApproveAsync(int projectId, DependencyKind kind, int id, CancellationToken cancellationToken = default);

    Task<Result> RejectAsync(int projectId, DependencyKind kind, int id, string? reason, CancellationToken cancellationToken = default);

    /// <summary>Soft-deletes a dependency (managers), or withdraws one's own proposal.</summary>
    Task<Result> RemoveAsync(int projectId, DependencyKind kind, int id, CancellationToken cancellationToken = default);
}

/// <summary>
/// Module and task dependency management (Phase 2, Step 7). Dependencies are never created automatically: managers add them,
/// assignees may only propose them for their own tasks. Same project only, no self-dependencies, no cycles (Approved and Proposed edges
/// both count, across modules and tasks). Every change bumps <see cref="Project.GraphRevision"/> so that two concurrent edits of one
/// project's graph cannot both be saved (the second gets the Data.Concurrency error).
/// </summary>
public sealed class DependencyService(
    IApplicationDbContext db,
    IProjectAccessService access,
    ICurrentUser currentUser,
    ProjectActivityWriter activity,
    IAuditService audit,
    TimeProvider clock) : IDependencyService
{
    private static readonly Error NotAllowed = Error.Forbidden("Dependency.Forbidden", "You are not allowed to change the dependencies of this project.");
    private static readonly Error NoView = Error.Forbidden("Dependency.Forbidden", "You are not allowed to view the dependencies of this project.");
    private static readonly Error Archived = Error.Conflict("Project.Archived", "Archived projects are read-only. Restore the project first.");

    // ---------------------------------------------------------------- queries

    public async Task<IReadOnlyList<DependencyOverviewItem>> OverviewAsync(CancellationToken cancellationToken = default)
    {
        var perms = await access.GetPermissionsAsync(cancellationToken);
        var projects = await access.VisibleProjectsAsync(cancellationToken);
        if (!perms.Contains(P.ViewDependencies) && !perms.Contains(P.ManageDependencies))
        {
            var me = currentUser.EmployeeId ?? -1;
            projects = projects.Where(p => p.ProjectManagerEmployeeId == me);
        }

        var rows = await projects.AsNoTracking().Where(p => !p.IsArchived).OrderBy(p => p.Name)
            .Select(p => new
            {
                p.Id, p.Code, p.Name, p.Status,
                ModuleApproved = db.ModuleDependencies.Count(d => d.ProjectId == p.Id && d.Status == DependencyStatus.Approved),
                TaskApproved = db.TaskDependencies.Count(d => d.ProjectId == p.Id && d.Status == DependencyStatus.Approved),
                Proposed = db.ModuleDependencies.Count(d => d.ProjectId == p.Id && d.Status == DependencyStatus.Proposed)
                    + db.TaskDependencies.Count(d => d.ProjectId == p.Id && d.Status == DependencyStatus.Proposed),
                ModuleBlocking = db.ModuleDependencies.Count(d => d.ProjectId == p.Id && d.Status == DependencyStatus.Approved
                    && db.ProjectModules.Any(m => m.Id == d.DependsOnModuleId && m.Status != ModuleStatus.Completed && m.Status != ModuleStatus.Cancelled)),
                TaskBlocking = db.TaskDependencies.Count(d => d.ProjectId == p.Id && d.Status == DependencyStatus.Approved
                    && db.ProjectTasks.Any(t => t.Id == d.DependsOnTaskId && t.Status != ProjectTaskStatus.Completed && t.Status != ProjectTaskStatus.Cancelled)),
            }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new DependencyOverviewItem(r.Id, r.Code, r.Name, r.Status, r.ModuleApproved + r.TaskApproved, r.Proposed,
            r.ModuleBlocking + r.TaskBlocking))];
    }

    public async Task<Result<ProjectDependenciesDto>> ListAsync(int projectId, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists)
        {
            return CommonErrors.NotFound(nameof(Project), projectId);
        }

        if (!rights.CanViewDependencies)
        {
            return NoView;
        }

        var graph = (await ProjectGraphData.LoadAsync(db, projectId, Today(), includeProposed: true, cancellationToken))!;
        var rows = await RowsAsync(graph, rights, null, null, cancellationToken);
        var myTasks = await MyOpenTaskIdsAsync(projectId, cancellationToken);
        var canPropose = await CanProposeAsync(rights, cancellationToken) && myTasks.Count > 0;

        return new ProjectDependenciesDto(projectId, graph.ProjectCode, graph.ProjectName, graph.ProjectIsArchived,
            rights.CanManageDependencies && !graph.ProjectIsArchived, canPropose && !graph.ProjectIsArchived,
            [.. rows.Where(r => r.Kind == DependencyKind.Module)], [.. rows.Where(r => r.Kind == DependencyKind.Task)],
            Options(graph, DependencyKind.Module, openOnly: false), Options(graph, DependencyKind.Task, openOnly: false),
            [.. Options(graph, DependencyKind.Task, openOnly: true).Where(o => myTasks.Contains(o.Id))]);
    }

    public async Task<Result<ItemDependenciesDto>> ForModuleAsync(int projectId, int moduleId, CancellationToken cancellationToken = default)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists || !await db.ProjectModules.AnyAsync(m => m.Id == moduleId && m.ProjectId == projectId, cancellationToken))
        {
            return CommonErrors.NotFound(nameof(ProjectModule), moduleId);
        }

        if (!rights.CanView)
        {
            return CommonErrors.OutOfScope;
        }

        var graph = (await ProjectGraphData.LoadAsync(db, projectId, Today(), includeProposed: true, cancellationToken))!;
        var rows = await RowsAsync(graph, rights, DependencyKind.Module, moduleId, cancellationToken);
        var manage = rights.CanManageDependencies && !graph.ProjectIsArchived;
        return new ItemDependenciesDto(DependencyKind.Module, moduleId,
            [.. rows.Where(r => r.DependentId == moduleId)], [.. rows.Where(r => r.PrerequisiteId == moduleId)], manage, false,
            manage ? [.. Options(graph, DependencyKind.Module, openOnly: false).Where(o => o.Id != moduleId)] : []);
    }

    public async Task<Result<ItemDependenciesDto>> ForTaskAsync(int taskId, CancellationToken cancellationToken = default)
    {
        var projectId = await db.ProjectTasks.Where(t => t.Id == taskId).Select(t => (int?)t.ProjectId).FirstOrDefaultAsync(cancellationToken);
        if (projectId is null)
        {
            return CommonErrors.NotFound(nameof(ProjectTask), taskId);
        }

        var rights = await access.GetAccessAsync(projectId.Value, cancellationToken);
        if (!rights.CanView)
        {
            return CommonErrors.OutOfScope;
        }

        var graph = (await ProjectGraphData.LoadAsync(db, projectId.Value, Today(), includeProposed: true, cancellationToken))!;
        var rows = await RowsAsync(graph, rights, DependencyKind.Task, taskId, cancellationToken);
        var node = graph.Nodes[ProjectGraphData.TaskKey(taskId)];

        // Prerequisite modules of the task's module also hold the task back; show them read-only.
        var moduleRows = await RowsAsync(graph, rights, DependencyKind.Module, node.ModuleId, cancellationToken);
        var manage = rights.CanManageDependencies && !graph.ProjectIsArchived;
        var propose = !manage && !graph.ProjectIsArchived && node.IsOpen && await CanProposeAsync(rights, cancellationToken)
            && (await MyOpenTaskIdsAsync(projectId.Value, cancellationToken)).Contains(taskId);

        return new ItemDependenciesDto(DependencyKind.Task, taskId,
            [.. rows.Where(r => r.DependentId == taskId), .. moduleRows.Where(r => r.DependentId == node.ModuleId && r.Status != DependencyStatus.Rejected)],
            [.. rows.Where(r => r.PrerequisiteId == taskId)], manage, propose,
            manage || propose ? [.. Options(graph, DependencyKind.Task, openOnly: false).Where(o => o.Id != taskId)] : []);
    }

    // ---------------------------------------------------------------- commands

    public async Task<Result<int>> AddAsync(int projectId, DependencyInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        if (!rights.Exists)
        {
            return CommonErrors.NotFound(nameof(Project), projectId);
        }

        if (!rights.CanView)
        {
            return CommonErrors.OutOfScope;
        }

        if (!Enum.IsDefined(input.Kind) || input.DependentId <= 0 || input.PrerequisiteId <= 0)
        {
            return Error.Validation("Dependency.Invalid", "Select both items of the dependency.");
        }

        if (input.Note?.Trim().Length > 300)
        {
            return Error.Validation("Dependency.Note", "The note can be at most 300 characters.");
        }

        if (input.DependentId == input.PrerequisiteId)
        {
            return Error.Validation("Dependency.Self", $"A {Noun(input.Kind)} cannot depend on itself.");
        }

        var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
        if (project.IsArchived)
        {
            return Archived;
        }

        var graph = (await ProjectGraphData.LoadAsync(db, projectId, Today(), includeProposed: true, cancellationToken))!;
        var dependentKey = Key(input.Kind, input.DependentId);
        var prerequisiteKey = Key(input.Kind, input.PrerequisiteId);
        if (!graph.Nodes.TryGetValue(dependentKey, out var dependent) || !graph.Nodes.TryGetValue(prerequisiteKey, out var prerequisite))
        {
            return Error.Validation("Dependency.OtherProject", $"Both {Noun(input.Kind)}s must belong to this project.");
        }

        var manage = rights.CanManageDependencies;
        if (!manage && !(input.Kind == DependencyKind.Task && await CanProposeAsync(rights, cancellationToken)
                && (await MyOpenTaskIdsAsync(projectId, cancellationToken)).Contains(input.DependentId)))
        {
            return NotAllowed;
        }

        if (!dependent.IsOpen)
        {
            return Error.Validation("Dependency.Closed", $"\"{dependent.Label}\" is already {dependent.Status.ToLowerInvariant()}; it cannot wait for anything.");
        }

        if (await ExistsAsync(input.Kind, input.DependentId, input.PrerequisiteId, cancellationToken))
        {
            return Error.Conflict("Dependency.Duplicate", "This dependency already exists or is waiting for approval.");
        }

        if (DependencyGraph.WouldCreateCycle(dependentKey, prerequisiteKey, graph.CombinedEdges()))
        {
            return Error.Conflict("Dependency.Cycle",
                $"\"{prerequisite.Label}\" already depends, directly or through other modules and tasks, on \"{dependent.Label}\". " +
                "Adding this dependency would create a circular dependency.");
        }

        var status = manage ? DependencyStatus.Approved : DependencyStatus.Proposed;
        var now = clock.GetUtcNow().UtcDateTime;
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        AuditableEntity entity = input.Kind == DependencyKind.Module
            ? db.ModuleDependencies.Add(new ModuleDependency(projectId, input.DependentId, input.PrerequisiteId, status, note, currentUser.EmployeeId, now)).Entity
            : db.TaskDependencies.Add(new TaskDependency(projectId, input.DependentId, input.PrerequisiteId, status, note, currentUser.EmployeeId, now)).Entity;
        project.TouchGraph();

        var verb = manage ? "added" : "proposed";
        var values = new { input.Kind, Dependent = dependent.Label, Prerequisite = prerequisite.Label, Status = status, Note = note };
        await activity.AddAsync(projectId, ProjectActivityType.DependencyAdded,
            $"Dependency {verb}: \"{dependent.Label}\" waits for \"{prerequisite.Label}\"", null, values,
            input.Kind == DependencyKind.Module ? input.DependentId : dependent.ModuleId, input.Kind == DependencyKind.Task ? input.DependentId : null,
            cancellationToken: cancellationToken);
        audit.Add(manage ? "Project.DependencyAdded" : "Project.DependencyProposed", EntityName(input.Kind), null, null, values);

        var saved = await SaveAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : entity.Id;
    }

    public Task<Result> ApproveAsync(int projectId, DependencyKind kind, int id, CancellationToken cancellationToken = default) =>
        DecideAsync(projectId, kind, id, approve: true, null, cancellationToken);

    public Task<Result> RejectAsync(int projectId, DependencyKind kind, int id, string? reason, CancellationToken cancellationToken = default) =>
        DecideAsync(projectId, kind, id, approve: false, reason, cancellationToken);

    public async Task<Result> RemoveAsync(int projectId, DependencyKind kind, int id, CancellationToken cancellationToken = default)
    {
        var (dependency, project, rights, error) = await LoadAsync(projectId, kind, id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var ownProposal = dependency!.Status == DependencyStatus.Proposed && dependency.RequestedBy is { } by && by == currentUser.EmployeeId;
        if (!rights!.CanManageDependencies && !ownProposal)
        {
            return NotAllowed;
        }

        var graph = (await ProjectGraphData.LoadAsync(db, projectId, Today(), includeProposed: true, cancellationToken))!;
        var label = Describe(graph, kind, dependency);
        if (kind == DependencyKind.Module)
        {
            db.ModuleDependencies.Remove((ModuleDependency)dependency.Entity);
        }
        else
        {
            db.TaskDependencies.Remove((TaskDependency)dependency.Entity);
        }

        project!.TouchGraph();
        await activity.AddAsync(projectId, ProjectActivityType.DependencyRemoved,
            $"Dependency {(ownProposal && !rights.CanManageDependencies ? "proposal withdrawn" : "removed")}: {label}",
            new { kind, dependency.Status }, null, ModuleOf(graph, kind, dependency), kind == DependencyKind.Task ? dependency.DependentId : null,
            cancellationToken: cancellationToken);
        audit.Add("Project.DependencyRemoved", EntityName(kind), Id(id), new { kind, dependency.DependentId, dependency.PrerequisiteId, dependency.Status }, null);
        return await SaveAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<Result> DecideAsync(int projectId, DependencyKind kind, int id, bool approve, string? reason, CancellationToken cancellationToken)
    {
        var (dependency, project, rights, error) = await LoadAsync(projectId, kind, id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (!rights!.CanManageDependencies)
        {
            return NotAllowed;
        }

        if (dependency!.Status != DependencyStatus.Proposed)
        {
            return Error.Conflict("Dependency.NotProposed", "Only proposed dependencies can be approved or rejected.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var graph = (await ProjectGraphData.LoadAsync(db, projectId, Today(), includeProposed: true, cancellationToken))!;
        if (kind == DependencyKind.Module)
        {
            var d = (ModuleDependency)dependency.Entity;
            if (approve) { d.Approve(currentUser.EmployeeId, now); } else { d.Reject(currentUser.EmployeeId, now, reason); }
        }
        else
        {
            var d = (TaskDependency)dependency.Entity;
            if (approve) { d.Approve(currentUser.EmployeeId, now); } else { d.Reject(currentUser.EmployeeId, now, reason); }
        }

        project!.TouchGraph();
        var label = Describe(graph, kind, dependency);
        await activity.AddAsync(projectId, approve ? ProjectActivityType.DependencyApproved : ProjectActivityType.DependencyRejected,
            $"Dependency {(approve ? "approved" : "rejected")}: {label}", new { Status = DependencyStatus.Proposed },
            new { Status = approve ? DependencyStatus.Approved : DependencyStatus.Rejected }, ModuleOf(graph, kind, dependency),
            kind == DependencyKind.Task ? dependency.DependentId : null, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), cancellationToken);
        audit.Add(approve ? "Project.DependencyApproved" : "Project.DependencyRejected", EntityName(kind), Id(id),
            new { Status = DependencyStatus.Proposed }, new { Status = approve ? DependencyStatus.Approved : DependencyStatus.Rejected, Reason = reason });
        return await SaveAsync(cancellationToken);
    }

    private sealed record LoadedDependency(AuditableEntity Entity, int DependentId, int PrerequisiteId, DependencyStatus Status, int? RequestedBy);

    private async Task<(LoadedDependency? Dependency, Project? Project, ProjectAccess? Rights, Error? Error)> LoadAsync(
        int projectId, DependencyKind kind, int id, CancellationToken cancellationToken)
    {
        var rights = await access.GetAccessAsync(projectId, cancellationToken);
        LoadedDependency? loaded = kind switch
        {
            DependencyKind.Module => await db.ModuleDependencies.Where(d => d.Id == id && d.ProjectId == projectId)
                .Select(d => new LoadedDependency(d, d.ModuleId, d.DependsOnModuleId, d.Status, d.RequestedByEmployeeId)).FirstOrDefaultAsync(cancellationToken),
            DependencyKind.Task => await db.TaskDependencies.Where(d => d.Id == id && d.ProjectId == projectId)
                .Select(d => new LoadedDependency(d, d.TaskId, d.DependsOnTaskId, d.Status, d.RequestedByEmployeeId)).FirstOrDefaultAsync(cancellationToken),
            _ => null,
        };
        if (!rights.Exists || loaded is null)
        {
            return (null, null, null, CommonErrors.NotFound("Dependency", id));
        }

        if (!rights.CanView)
        {
            return (null, null, null, CommonErrors.OutOfScope);
        }

        var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
        return project.IsArchived ? (null, null, null, Archived) : (loaded, project, rights, null);
    }

    private async Task<List<DependencyRow>> RowsAsync(ProjectGraphData graph, ProjectAccess rights, DependencyKind? kind, int? itemId,
        CancellationToken cancellationToken)
    {
        var me = currentUser.EmployeeId;
        var manage = rights.CanManageDependencies && !graph.ProjectIsArchived;
        var raw = new List<(DependencyKind Kind, int Id, int Dependent, int Prerequisite, DependencyStatus Status, string? Note, int? RequestedBy,
            int? DecidedBy, DateTime CreatedAtUtc)>();
        if (kind is null or DependencyKind.Module)
        {
            var q = db.ModuleDependencies.AsNoTracking().Where(d => d.ProjectId == graph.ProjectId);
            if (kind is not null && itemId is { } m)
            {
                q = q.Where(d => d.ModuleId == m || d.DependsOnModuleId == m);
            }

            raw.AddRange((await q.Select(d => new { d.Id, d.ModuleId, d.DependsOnModuleId, d.Status, d.Note, d.RequestedByEmployeeId, d.ApprovedByEmployeeId, d.CreatedAtUtc })
                .ToListAsync(cancellationToken)).Select(d => (DependencyKind.Module, d.Id, d.ModuleId, d.DependsOnModuleId, d.Status, d.Note,
                    d.RequestedByEmployeeId, d.ApprovedByEmployeeId, d.CreatedAtUtc)));
        }

        if (kind is null or DependencyKind.Task)
        {
            var q = db.TaskDependencies.AsNoTracking().Where(d => d.ProjectId == graph.ProjectId);
            if (kind is not null && itemId is { } t)
            {
                q = q.Where(d => d.TaskId == t || d.DependsOnTaskId == t);
            }

            raw.AddRange((await q.Select(d => new { d.Id, d.TaskId, d.DependsOnTaskId, d.Status, d.Note, d.RequestedByEmployeeId, d.ApprovedByEmployeeId, d.CreatedAtUtc })
                .ToListAsync(cancellationToken)).Select(d => (DependencyKind.Task, d.Id, d.TaskId, d.DependsOnTaskId, d.Status, d.Note,
                    d.RequestedByEmployeeId, d.ApprovedByEmployeeId, d.CreatedAtUtc)));
        }

        var people = raw.SelectMany(r => new[] { r.RequestedBy, r.DecidedBy }).OfType<int>().Distinct().ToList();
        var names = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id))
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName }).ToDictionaryAsync(e => e.Id, e => e.Name, cancellationToken);

        return [.. raw.Select(r =>
        {
            var dep = graph.Nodes[Key(r.Kind, r.Dependent)];
            var pre = graph.Nodes[Key(r.Kind, r.Prerequisite)];
            var preDone = !pre.IsOpen;
            return new DependencyRow(r.Id, r.Kind, r.Dependent, dep.Label, dep.Status, r.Prerequisite, pre.Label, pre.Status, preDone, r.Status, r.Note,
                r.RequestedBy is { } a ? names.GetValueOrDefault(a) : null, r.DecidedBy is { } b && r.Status != DependencyStatus.Proposed ? names.GetValueOrDefault(b) : null,
                r.CreatedAtUtc, r.Status == DependencyStatus.Approved && !preDone && dep.IsOpen,
                manage && r.Status == DependencyStatus.Proposed,
                manage || (r.Status == DependencyStatus.Proposed && r.RequestedBy == me && me is not null && !graph.ProjectIsArchived));
        })
        .OrderBy(r => r.Status == DependencyStatus.Rejected).ThenByDescending(r => r.Status == DependencyStatus.Proposed)
        .ThenBy(r => r.DependentLabel, StringComparer.Ordinal).ThenBy(r => r.PrerequisiteLabel, StringComparer.Ordinal)];
    }

    private static List<DependencyOption> Options(ProjectGraphData graph, DependencyKind kind, bool openOnly) =>
        [.. graph.Nodes.Values.Where(n => n.Kind == kind && (!openOnly || n.IsOpen))
            .OrderBy(n => kind == DependencyKind.Task ? n.EntityId : 0).ThenBy(n => n.Label, StringComparer.Ordinal)
            .Select(n => new DependencyOption(n.EntityId, n.Label + (n.IsOpen ? string.Empty : $" ({n.Status.ToLowerInvariant()})"), n.ModuleId))];

    private async Task<bool> CanProposeAsync(ProjectAccess rights, CancellationToken cancellationToken) =>
        rights.CanView && (await access.GetPermissionsAsync(cancellationToken)).Contains(P.UpdateOwnTasks);

    private async Task<HashSet<int>> MyOpenTaskIdsAsync(int projectId, CancellationToken cancellationToken)
    {
        if (currentUser.EmployeeId is not { } me)
        {
            return [];
        }

        return [.. await db.TaskAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == me && a.ReleasedOn == null && a.Task!.ProjectId == projectId
                && a.Task.Status != ProjectTaskStatus.Completed && a.Task.Status != ProjectTaskStatus.Cancelled)
            .Select(a => a.TaskId).ToListAsync(cancellationToken)];
    }

    private Task<bool> ExistsAsync(DependencyKind kind, int dependent, int prerequisite, CancellationToken cancellationToken) =>
        kind == DependencyKind.Module
            ? db.ModuleDependencies.AnyAsync(d => d.ModuleId == dependent && d.DependsOnModuleId == prerequisite && d.Status != DependencyStatus.Rejected, cancellationToken)
            : db.TaskDependencies.AnyAsync(d => d.TaskId == dependent && d.DependsOnTaskId == prerequisite && d.Status != DependencyStatus.Rejected, cancellationToken);

    private static string Describe(ProjectGraphData graph, DependencyKind kind, LoadedDependency d) =>
        $"\"{graph.Nodes[Key(kind, d.DependentId)].Label}\" waits for \"{graph.Nodes[Key(kind, d.PrerequisiteId)].Label}\"";

    private static int ModuleOf(ProjectGraphData graph, DependencyKind kind, LoadedDependency d) =>
        kind == DependencyKind.Module ? d.DependentId : graph.Nodes[Key(kind, d.DependentId)].ModuleId;

    private static string Key(DependencyKind kind, int id) => kind == DependencyKind.Module ? ProjectGraphData.ModuleKey(id) : ProjectGraphData.TaskKey(id);

    private static string Noun(DependencyKind kind) => kind == DependencyKind.Module ? "module" : "task";

    private static string EntityName(DependencyKind kind) => kind == DependencyKind.Module ? nameof(ModuleDependency) : nameof(TaskDependency);

    private static string Id(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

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
            return Error.Conflict("Dependency.SaveConflict", "The dependency conflicts with existing data (for example a duplicate dependency). Reload and try again.");
        }
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
}
