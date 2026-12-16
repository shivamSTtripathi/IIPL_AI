using IIPL.Application.Leave;
using IIPL.Shared.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Jobs;

public sealed class BirthdayJobOptions
{
    public const string SectionName = "BirthdayJobs";

    public bool Enabled { get; set; } = true;

    /// <summary>Local India time at which the day's birthday greetings are sent.</summary>
    public TimeOnly RunAt { get; set; } = new(0, 5);
}

/// <summary>
/// Sends the day's birthday greetings shortly after midnight India time, and once at startup in case the server was off at that time.
/// Safe to repeat: the greeting service records one greeting per employee per year, so a second run adds nothing.
/// The on/off switch HR controls is "Send birthday greetings" in Leave settings; this option only turns the in-process job off.
/// </summary>
public sealed class BirthdayGreetingJob(IServiceScopeFactory scopes, TimeProvider clock, IOptions<BirthdayJobOptions> options,
    ILogger<BirthdayGreetingJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        await RunAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = DelayUntilNextRun();
            logger.LogInformation("Next birthday greetings in {Delay}", delay);
            try
            {
                await Task.Delay(delay, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunAsync(stoppingToken);
        }
    }

    private TimeSpan DelayUntilNextRun()
    {
        var nowIst = IndiaTime.ToIst(clock.GetUtcNow().UtcDateTime);
        var next = DateOnly.FromDateTime(nowIst).ToDateTime(options.Value.RunAt);
        if (next <= nowIst)
        {
            next = next.AddDays(1);
        }

        return next - nowIst;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sent = await scope.ServiceProvider.GetRequiredService<IBirthdayService>().EnsureTodayGreetingsAsync(cancellationToken);
            if (sent > 0)
            {
                logger.LogInformation("Sent {Count} birthday greeting(s)", sent);
            }
        }
#pragma warning disable CA1031 // Log and continue; the next run retries and greetings are idempotent.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "Sending birthday greetings failed");
        }
    }
}
