namespace IIPL.Domain.Projects;

/// <summary>A task's contribution to a progress roll-up.</summary>
public readonly record struct TaskProgressInput(ProjectTaskStatus Status, byte ProgressPercent, decimal? EstimatedHours);

/// <summary>
/// Progress roll-up for modules and projects: the average of task progress weighted by estimated hours.
/// Tasks without an estimate count as 1 hour; cancelled tasks are ignored; completed tasks count as 100%.
/// Returns null when there are no tasks to measure, so callers never show an invented percentage.
/// </summary>
public static class ProgressCalculator
{
    public static int? Weighted(IEnumerable<TaskProgressInput> tasks)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        decimal weightSum = 0, weighted = 0;
        foreach (var t in tasks)
        {
            if (t.Status == ProjectTaskStatus.Cancelled)
            {
                continue;
            }

            var weight = t.EstimatedHours is > 0 ? t.EstimatedHours.Value : 1m;
            var progress = t.Status == ProjectTaskStatus.Completed ? 100 : Math.Min((int)t.ProgressPercent, 100);
            weightSum += weight;
            weighted += weight * progress;
        }

        return weightSum == 0 ? null : (int)Math.Round(weighted / weightSum, MidpointRounding.AwayFromZero);
    }
}
