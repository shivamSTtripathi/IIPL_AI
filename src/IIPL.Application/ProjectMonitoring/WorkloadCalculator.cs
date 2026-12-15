using IIPL.Domain.Projects;

namespace IIPL.Application.ProjectMonitoring;

/// <summary>A task as seen by the monitoring calculations.</summary>
public readonly record struct MonitoredTask(ProjectTaskStatus Status, byte ProgressPercent, decimal? EstimatedHours, DateOnly? DueDate);

/// <summary>Task totals. Pending = Backlog + To do; In progress includes Under review. Cancelled tasks count only in <see cref="Cancelled"/>.</summary>
public sealed record TaskTotals(int Total, int Completed, int InProgress, int Pending, int Blocked, int Overdue, int Cancelled)
{
    public static TaskTotals Empty { get; } = new(0, 0, 0, 0, 0, 0, 0);

    public int Open => InProgress + Pending + Blocked;

    /// <summary>Completed share of non-cancelled tasks, or null without tasks.</summary>
    public int? CompletionPercent => Total - Cancelled == 0 ? null : (int)Math.Round(100m * Completed / (Total - Cancelled), MidpointRounding.AwayFromZero);
}

/// <summary>Workload of open tasks. Remaining hours use only tasks that have an estimate; the others are counted separately.</summary>
public sealed record WorkloadFigures(int OpenTasks, decimal EstimatedHours, decimal RemainingHours, int OpenTasksWithoutEstimate);

/// <summary>Pure calculations shared by employee and project monitoring and the dashboard (Phase 2, Step 6).</summary>
public static class WorkloadCalculator
{
    public static TaskTotals Totals(IEnumerable<MonitoredTask> tasks, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        int total = 0, completed = 0, inProgress = 0, pending = 0, blocked = 0, overdue = 0, cancelled = 0;
        foreach (var t in tasks)
        {
            total++;
            switch (t.Status)
            {
                case ProjectTaskStatus.Completed: completed++; break;
                case ProjectTaskStatus.Cancelled: cancelled++; break;
                case ProjectTaskStatus.Blocked: blocked++; break;
                case ProjectTaskStatus.InProgress or ProjectTaskStatus.UnderReview: inProgress++; break;
                default: pending++; break;
            }

            if (IsOpen(t.Status) && t.DueDate is { } due && due < today)
            {
                overdue++;
            }
        }

        return new TaskTotals(total, completed, inProgress, pending, blocked, overdue, cancelled);
    }

    /// <summary>Open-task workload: estimated hours and what is left of them given each task's progress.</summary>
    public static WorkloadFigures Workload(IEnumerable<MonitoredTask> tasks)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        int open = 0, noEstimate = 0;
        decimal estimated = 0, remaining = 0;
        foreach (var t in tasks.Where(t => IsOpen(t.Status)))
        {
            open++;
            if (t.EstimatedHours is not { } hours || hours <= 0)
            {
                noEstimate++;
                continue;
            }

            estimated += hours;
            remaining += hours * (100 - Math.Min((int)t.ProgressPercent, 100)) / 100m;
        }

        return new WorkloadFigures(open, estimated, Math.Round(remaining, 2), noEstimate);
    }

    /// <summary>Weighted progress (see <see cref="ProgressCalculator"/>), or null without tasks.</summary>
    public static int? Progress(IEnumerable<MonitoredTask> tasks) =>
        ProgressCalculator.Weighted(tasks.Select(t => new TaskProgressInput(t.Status, t.ProgressPercent, t.EstimatedHours)));

    public static bool IsOpen(ProjectTaskStatus status) => status is not (ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled);
}
