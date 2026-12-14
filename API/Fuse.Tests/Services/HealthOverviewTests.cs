using System.Text.Json;
using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Areas.Logging;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Services.Worker;
using Fuse.Tests.TestInfrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class HealthOverviewTests
{
    private static readonly DateTime Checked = DateTime.UtcNow;
    private static readonly EnvironmentInfo Environment = new(Guid.NewGuid(), "Warehouse", null, []);
    private static readonly ApplicationInstance Target = new(
        Guid.NewGuid(), Environment.Id, null, null, new Uri("https://warehouse.test/Health?name=A"),
        null, "1.0", [], [], Checked, Checked);
    private static readonly Application App = new(
        Guid.NewGuid(), "Invoicing", null, null, null, null, null, null, null, [], [Target], [], Checked, Checked);
    private static readonly InstanceHealthResult Healthy = new(
        Target.Id, App.Id, App.Name, Environment.Id, Environment.Name, Target.HealthUri!.ToString(),
        HealthCheckProvider.Internal, InstanceHealthState.Healthy, Checked, 11, 200, ResponseSummary: "ready");

    private static async Task<HealthOverview> ReadAsync(Application app, IReadOnlyList<InstanceHealthResult> rows,
        HealthCheckProvider provider = HealthCheckProvider.Internal)
    {
        var store = new InMemoryFuseStore();
        await store.UpdateAsync(snapshot => snapshot with
        {
            AppSettings = new AppSettings(HealthCheckProvider: provider),
            Environments = [Environment],
            Applications = [app]
        });
        var healthStore = new Mock<IHealthMonitoringStore>(MockBehavior.Strict);
        healthStore.Setup(x => x.GetCurrentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        using var service = new HealthMonitoringService(store, healthStore.Object, Mock.Of<IKumaHealthService>(),
            Mock.Of<ILogService>(), NullLogger<HealthMonitoringService>.Instance);
        return await service.GetOverviewAsync();
    }

    [Fact]
    public async Task AlreadyDispatchedChange_CanCompleteWhileWorkerIsDisposed()
    {
        var store = new InMemoryFuseStore();
        HealthMonitoringService? worker = null;
        // Event invocation takes a snapshot of subscribers before calling the first one.
        store.Changed += _ => worker!.Dispose();
        worker = new HealthMonitoringService(store, Mock.Of<IHealthMonitoringStore>(), Mock.Of<IKumaHealthService>(),
            Mock.Of<ILogService>(), NullLogger<HealthMonitoringService>.Instance);

        await store.UpdateAsync(s => s with { Tags = [new Tag(Guid.NewGuid(), "Last edit", null, null)] });
        Assert.Single((await store.GetAsync()).Tags);
    }

    [Fact]
    public async Task StoreChangeDuringErrorReporting_WakesTheNextCycleWithoutCancellingADisposedSource()
    {
        var store = new InMemoryFuseStore();
        await store.UpdateAsync(s => s with { AppSettings = new AppSettings(HealthCheckProvider: HealthCheckProvider.Internal) });
        var history = new Mock<IHealthMonitoringStore>();
        var nextCycle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        history.Setup(h => h.RemoveOrphansAsync(It.IsAny<IReadOnlySet<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    return Task.FromException(new IOException("Health storage unavailable"));
                nextCycle.TrySetResult();
                return Task.CompletedTask;
            });

        // Raise a real change between completion of the failed cycle and the
        // worker's next wait. A writer must never inherit an exception here.
        var saved = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new Mock<ILogService>();
        log.Setup(l => l.LogAsync(It.IsAny<SystemLogEntry>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                var error = await Record.ExceptionAsync(() => store.UpdateAsync(s => s with
                {
                    Tags = [new Tag(Guid.NewGuid(), "Inventory edit", null, null)]
                }));
                saved.TrySetResult(error);
            });

        using var worker = new HealthMonitoringService(store, history.Object, Mock.Of<IKumaHealthService>(),
            log.Object, NullLogger<HealthMonitoringService>.Instance);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(deadline.Token);
        try
        {
            Assert.Null(await saved.Task.WaitAsync(deadline.Token));
            Assert.Single((await store.GetAsync()).Tags);
            await nextCycle.Task.WaitAsync(deadline.Token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("application")]
    [InlineData("environment")]
    [InlineData("path")]
    [InlineData("query")]
    [InlineData("new")]
    public async Task Overview_WaitsForAnObservationOfTheCurrentTarget(string change)
    {
        var previous = change switch
        {
            "provider" => Healthy with { Provider = HealthCheckProvider.Kuma, MonitorName = "Old monitor" },
            "application" => Healthy with { ApplicationId = Guid.NewGuid() },
            "environment" => Healthy with { EnvironmentId = Guid.NewGuid() },
            "path" => Healthy with { HealthUrl = "https://warehouse.test/health?name=A" },
            "query" => Healthy with { HealthUrl = "https://warehouse.test/Health?name=a" },
            _ => Healthy
        };

        var overview = await ReadAsync(App, change == "new" ? [] : [previous]);

        var pending = Assert.Single(overview.Results);
        Assert.Equal((0, 0, 1), (overview.Healthy, overview.Unhealthy, overview.Unknown));
        Assert.Equal(Target.Id, pending.InstanceId);
        Assert.Equal(App.Id, pending.ApplicationId);
        Assert.Equal(Environment.Id, pending.EnvironmentId);
        Assert.Equal(Target.HealthUri!.ToString(), pending.HealthUrl);
        Assert.Equal(overview.Provider, pending.Provider);
        Assert.Equal(InstanceHealthState.Unknown, pending.State);
        Assert.Equal("pending", pending.FailureCategory);
        Assert.Null(pending.HttpStatusCode);
        Assert.Null(pending.DurationMs);
        Assert.Null(pending.MonitorName);
        Assert.Null(pending.ResponseSummary);
        Assert.False(JsonSerializer.SerializeToElement(pending, JsonSerializerOptions.Web).TryGetProperty("checkedAt", out _));
    }

    [Fact]
    public async Task Overview_ExcludesOrphansAndRemovedUrlsAndUsesCurrentNames()
    {
        var disabled = Target with { Id = Guid.NewGuid(), HealthUri = null };
        var app = App with { Instances = [Target, disabled] };
        var overview = await ReadAsync(app, [
            Healthy with { InstanceId = Guid.NewGuid() },
            Healthy with { InstanceId = disabled.Id },
            Healthy with { ApplicationName = "Former name", EnvironmentName = "Former environment" }
        ]);

        var current = Assert.Single(overview.Results);
        Assert.Equal(Healthy, current);
        Assert.Equal((1, 0, 0), (overview.Healthy, overview.Unhealthy, overview.Unknown));
        Assert.True(JsonSerializer.SerializeToElement(current, JsonSerializerOptions.Web).TryGetProperty("checkedAt", out _));
    }

    [Theory]
    [InlineData(HealthCheckProvider.None)]
    [InlineData(HealthCheckProvider.Kuma)]
    public async Task Overview_DisabledOrMissingProviderReturnsNoOldObservations(HealthCheckProvider provider)
    {
        var overview = await ReadAsync(App, [Healthy], provider);
        Assert.Empty(overview.Results);
        Assert.Equal((0, 0, 0), (overview.Healthy, overview.Unhealthy, overview.Unknown));
        if (provider == HealthCheckProvider.Kuma) Assert.False(overview.ProviderAvailable);
    }
}
