using IIPL.Application.Abstractions;
using IIPL.Application.Attendance;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Jobs;

public sealed class AttendanceJobOptions
{
    public const string SectionName = "AttendanceJobs";

    public bool Enabled { get; set; } = true;

    /// <summary>Local India time at which the previous day is closed (midnight reset of missed punch-outs).</summary>
    public TimeOnly CloseDayAt { get; set; } = new(0, 0);

    /// <summary>On startup, close up to this many past days that were missed (e.g. server was off).</summary>
    public int CatchUpDays { get; set; } = 7;
}

/// <summary>
/// Finalises past attendance days at midnight India time (open sessions become Incomplete,
/// missing attendance becomes Absent). Runs in-process; Hangfire can replace it when more jobs exist.
/// </summary>
public sealed class DailyAttendanceCloseJob(IServiceScopeFactory scopes, TimeProvider clock, IOptions<AttendanceJobOptions> options,
    ILogger<DailyAttendanceCloseJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        await CatchUpAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = DelayUntilNextRun();
            logger.LogInformation("Next attendance day close in {Delay}", delay);
            try
            {
                await Task.Delay(delay, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // The timer can wake a moment before midnight; a one-minute margin makes sure the day that just ended is closed.
            await CloseAsync(IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime.AddMinutes(1)).AddDays(-1), stoppingToken);
        }
    }

    private TimeSpan DelayUntilNextRun()
    {
        var nowIst = IndiaTime.ToIst(clock.GetUtcNow().UtcDateTime);
        var next = DateOnly.FromDateTime(nowIst).ToDateTime(options.Value.CloseDayAt);
        if (next <= nowIst)
        {
            next = next.AddDays(1);
        }

        return next - nowIst;
    }

    private async Task CatchUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
            for (var d = today.AddDays(-options.Value.CatchUpDays); d < today; d = d.AddDays(1))
            {
                var day = d;
                var hasOpen = await db.AttendanceRecords.AnyAsync(r => r.AttendanceDate == day && !r.IsClosed, cancellationToken);
                var hasAny = await db.AttendanceRecords.AnyAsync(r => r.AttendanceDate == day, cancellationToken);
                if (hasOpen || !hasAny)
                {
                    await CloseAsync(day, cancellationToken);
                }
            }
        }
#pragma warning disable CA1031 // A failed catch-up must not stop the host.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Attendance catch-up failed");
        }
    }

    private async Task CloseAsync(DateOnly date, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IDailyAttendanceProcessor>().CloseDayAsync(date, cancellationToken);
        }
#pragma warning disable CA1031 // Log and continue; the next run or catch-up retries.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Closing attendance day {Date} failed", date);
        }
    }
}
