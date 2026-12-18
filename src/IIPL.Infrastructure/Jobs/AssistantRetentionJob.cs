using IIPL.Application.Assistant;
using IIPL.Infrastructure.Assistant;
using IIPL.Shared.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Jobs;

/// <summary>
/// Periodically purges expired IIPL IntelliAssist conversations and messages beyond the configured retention period.
/// Runs at startup and once daily at 01:15 IST.
/// </summary>
public sealed class AssistantRetentionJob(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<IntelliAssistOptions> options,
    ILogger<AssistantRetentionJob> logger) : BackgroundService
{
    private static readonly TimeOnly RunAtIst = new(1, 15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        await RunOnceAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = DelayUntilNextRun();
            try
            {
                await Task.Delay(delay, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunOnceAsync(stoppingToken);
        }
    }

    private TimeSpan DelayUntilNextRun()
    {
        var nowIst = IndiaTime.ToIst(clock.GetUtcNow().UtcDateTime);
        var next = DateOnly.FromDateTime(nowIst).ToDateTime(RunAtIst);
        if (next <= nowIst)
        {
            next = next.AddDays(1);
        }

        return next - nowIst;
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<SqlAssistantConversationStore>();
            var deleted = await store.PurgeExpiredAsync(cancellationToken);
            if (deleted > 0)
            {
                logger.LogInformation("Purged {Count} expired IIPL IntelliAssist conversation(s)", deleted);
            }
        }
#pragma warning disable CA1031 // Background cleanup logs and retries on the next schedule without crashing host.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            logger.LogError(ex, "IIPL IntelliAssist retention cleanup failed");
        }
    }
}
