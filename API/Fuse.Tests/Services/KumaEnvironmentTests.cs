using System.Collections.Concurrent;
using System.Net;
using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Areas.Logging;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Services;
using Fuse.Core.Services.Worker;
using Fuse.Tests.TestInfrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class KumaEnvironmentTests
{
    private static readonly DateTime Now = DateTime.UtcNow;
    private static readonly Uri Target = new("https://local.test/status");
    private static ApplicationInstance Instance(Guid environment) =>
        new(Guid.NewGuid(), environment, null, null, Target, null, null, [], [], Now, Now);

    private static KumaIntegration Connection(string host, params Guid[] environments) =>
        new(Guid.NewGuid(), host, environments, null, null, new Uri($"https://{host}.test"), "fixture", Now, Now);

    private static Application App(params ApplicationInstance[] instances) =>
        new(Guid.NewGuid(), "Catalog", null, null, null, null, null, null, null, [], instances, [], Now, Now);

    private static HealthMonitoringService Health(IFuseStore store, IHealthMonitoringStore history, IKumaHealthService kuma) =>
        new(store, history, kuma, Mock.Of<ILogService>(), NullLogger<HealthMonitoringService>.Instance);

    private sealed class Metrics : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var first = request.RequestUri!.Host == "first.test";
            var name = first ? "North" : "South";
            var body = $$"""
                monitor_status{monitor_name="{{name}}",monitor_url="{{Target}}"} {{(first ? 1 : 0)}}
                monitor_status{monitor_name="Old",monitor_url="https://local.test/duplicate"} 1
                monitor_status{monitor_name="New",monitor_url="https://local.test/duplicate"} 0
                monitor_status{monitor_name="Marker",monitor_url="https://{{name}}.test/ready"} 1
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class OutageMetrics(string failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var host = request.RequestUri!.Host;
            if (host == "broken.test")
            {
                if (failure == "network") throw new HttpRequestException("Connection refused");
                if (failure == "http") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var type = failure == "html" ? "text/html" : "text/plain";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html>Sign in</html>", System.Text.Encoding.UTF8, type)
                });
            }

            var body = host == "empty.test"
                ? "# TYPE monitor_status gauge\n"
                : $"monitor_status{{monitor_name=\"Working\",monitor_url=\"{Target}\"}} 1\n";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Theory]
    [InlineData("network")]
    [InlineData("http")]
    [InlineData("html")]
    [InlineData("unexpected content")]
    public async Task Overview_FailedFeedIsDistinctFromAMissingMonitor(string failure)
    {
        var broken = Instance(Guid.NewGuid());
        var empty = Instance(Guid.NewGuid());
        var working = Instance(Guid.NewGuid());
        var unassigned = Instance(Guid.NewGuid());
        var shared = Instance(Guid.NewGuid());
        var unavailable = Connection("broken", broken.EnvironmentId, shared.EnvironmentId);
        var store = new InMemoryFuseStore();
        await store.UpdateAsync(s => s with
        {
            Applications = [App(broken, empty, working, unassigned, shared)],
            AppSettings = new AppSettings(HealthCheckProvider: HealthCheckProvider.Kuma),
            KumaIntegrations = [unavailable, Connection("empty", empty.EnvironmentId), Connection("working", working.EnvironmentId, shared.EnvironmentId)]
        });

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("kuma-metrics")).Returns(() => new HttpClient(new OutageMetrics(failure)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var kuma = new KumaMetricsService(NullLogger<KumaMetricsService>.Instance, factory.Object, store, cache);
        using var worker = Health(store, Mock.Of<IHealthMonitoringStore>(), kuma);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await kuma.StartAsync(deadline.Token);
        try
        {
            while (kuma.GetHealthStatus(Target.ToString(), working.EnvironmentId) is null)
                await Task.Delay(25, deadline.Token);
            var rows = (await worker.GetOverviewAsync()).Results.ToDictionary(x => x.InstanceId);
            Assert.Equal(InstanceHealthState.Healthy, rows[working.Id].State);
            Assert.Equal(InstanceHealthState.Healthy, rows[shared.Id].State);
            Assert.Null(rows[shared.Id].FailureCategory);
            Assert.Equal("monitor-not-found", rows[empty.Id].FailureCategory);
            Assert.Equal("monitor-not-found", rows[unassigned.Id].FailureCategory);
            Assert.Equal(InstanceHealthState.Unknown, rows[broken.Id].State);
            Assert.Equal(default, rows[broken.Id].CheckedAt);
            Assert.Equal("kuma-unavailable", rows[broken.Id].FailureCategory);

            // An old failure must not follow a connection that was just edited.
            await store.UpdateAsync(s => s with
            {
                KumaIntegrations = [unavailable with { UpdatedAt = Now.AddMinutes(1) }]
            });
            var changed = (await worker.GetOverviewAsync()).Results.Single(r => r.InstanceId == broken.Id);
            Assert.NotEqual("kuma-unavailable", changed.FailureCategory);
        }
        finally
        {
            await kuma.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SameUrl_UsesOnlyTheAssignedMonitorForStorageAndOverview()
    {
        var north = Instance(Guid.NewGuid());
        var south = Instance(Guid.NewGuid());
        var neither = Instance(Guid.NewGuid());
        var both = Instance(Guid.NewGuid());
        var app = App(north, south, neither, both);
        var first = Connection("first", north.EnvironmentId, both.EnvironmentId);
        var second = Connection("second", south.EnvironmentId, both.EnvironmentId);
        var store = new InMemoryFuseStore();
        await store.UpdateAsync(s => s with
        {
            AppSettings = new AppSettings(HealthCheckProvider: HealthCheckProvider.Kuma),
            Applications = [app], KumaIntegrations = [first, second]
        });

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient("kuma-metrics")).Returns(() => new HttpClient(new Metrics()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var kuma = new KumaMetricsService(NullLogger<KumaMetricsService>.Instance, factory.Object, store, cache);
        var saved = new ConcurrentDictionary<Guid, InstanceHealthResult>();
        var history = new Mock<IHealthMonitoringStore>();
        history.Setup(h => h.SaveAsync(It.IsAny<InstanceHealthResult>(), It.IsAny<CancellationToken>()))
            .Callback<InstanceHealthResult, CancellationToken>((row, _) => saved[row.InstanceId] = row)
            .Returns(Task.CompletedTask);
        history.Setup(h => h.GetCurrentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => saved.Values.ToArray());
        using var worker = Health(store, history.Object, kuma);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await kuma.StartAsync(deadline.Token);
            while (kuma.GetHealthStatus("https://south.test/ready") is null)
                await Task.Delay(25, deadline.Token);
            await worker.StartAsync(deadline.Token);
            while (saved.Count != 4)
                await Task.Delay(25, deadline.Token);

            foreach (var rows in new[] { saved.Values.ToArray(), (await worker.GetOverviewAsync()).Results.ToArray() })
            {
                var results = rows.ToDictionary(x => x.InstanceId);
                Assert.Equal(InstanceHealthState.Healthy, results[north.Id].State);
                Assert.Equal("North", results[north.Id].MonitorName);
                Assert.Equal(InstanceHealthState.Unhealthy, results[south.Id].State);
                Assert.Equal("South", results[south.Id].MonitorName);
                foreach (var instance in new[] { both, neither })
                {
                    Assert.Equal(InstanceHealthState.Unknown, results[instance.Id].State);
                    Assert.Null(results[instance.Id].MonitorName);
                }
            }

            Assert.Null(kuma.GetHealthStatus("https://local.test/duplicate", north.EnvironmentId));
            Assert.Null(kuma.GetHealthStatus(Target.ToString()));
            Assert.Null(kuma.GetHealthStatus(Target.ToString(), neither.EnvironmentId));
            Assert.Equal("North", kuma.GetHealthStatus(Target.ToString(), north.EnvironmentId)?.MonitorName);

            // No polling or storage cycle can repair stale data during these reads.
            await worker.StopAsync(deadline.Token);
            await store.UpdateAsync(s => s with { KumaIntegrations = [second] });
            var moved = (await worker.GetOverviewAsync()).Results.ToDictionary(x => x.InstanceId);
            Assert.Equal(InstanceHealthState.Unknown, moved[north.Id].State);
            Assert.Equal("South", moved[both.Id].MonitorName);
            await store.UpdateAsync(s => s with { KumaIntegrations = [second with { UpdatedAt = Now.AddMinutes(1) }] });
            Assert.Null(kuma.GetHealthStatus(Target.ToString(), south.EnvironmentId));
            await store.UpdateAsync(s => s with { KumaIntegrations = [second with { Uri = new Uri("https://new.test") }] });
            Assert.All((await worker.GetOverviewAsync()).Results, x => Assert.Equal(InstanceHealthState.Unknown, x.State));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            await kuma.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Overview_RejectsAStoredKumaResultFromAnUnassignedEnvironment()
    {
        var target = Instance(Guid.NewGuid());
        var app = App(target);
        var store = new InMemoryFuseStore();
        await store.UpdateAsync(s => s with
        {
            Applications = [app],
            AppSettings = new AppSettings(HealthCheckProvider: HealthCheckProvider.Kuma),
            KumaIntegrations = [Connection("unrelated", Guid.NewGuid())]
        });
        var result = new InstanceHealthResult(target.Id, app.Id, app.Name, target.EnvironmentId, null,
            Target.ToString(), HealthCheckProvider.Kuma, InstanceHealthState.Healthy, Now, MonitorName: "Unrelated");
        var history = new Mock<IHealthMonitoringStore>();
        history.Setup(h => h.GetCurrentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { result });
        using var worker = Health(store, history.Object, Mock.Of<IKumaHealthService>());
        var actual = Assert.Single((await worker.GetOverviewAsync()).Results);
        Assert.Equal(InstanceHealthState.Unknown, actual.State);
        Assert.Null(actual.MonitorName);
    }
}
