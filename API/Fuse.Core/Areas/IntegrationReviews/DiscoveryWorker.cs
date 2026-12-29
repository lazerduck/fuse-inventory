using Fuse.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed class DiscoveryWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<DiscoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var snapshot = await scope.ServiceProvider.GetRequiredService<IFuseStore>().GetAsync(stoppingToken);
                var now = clock.GetUtcNow();
                var due = snapshot.DiscoverySchedules.Where(p => p.Due(now)).OrderBy(p => p.NextRun).Take(8).ToArray();
                if (due.Length == 0) continue;
                var runner = scope.ServiceProvider.GetRequiredService<DiscoveryScheduleService>();
                foreach (var plan in due)
                    await runner.RunDueAsync(plan.Id, plan.Revision, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Scheduled discovery stopped with {ErrorType}", ex.GetType().Name);
            }
        }
    }
}
