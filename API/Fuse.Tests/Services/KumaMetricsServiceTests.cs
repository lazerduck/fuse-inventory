using Fuse.Core.Models;
using Fuse.Core.Responses;
using Fuse.Core.Services;
using Fuse.Tests.TestInfrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Http;
using Moq;
using Moq.Protected;
using System.Net;
using Xunit;
using Fuse.Tests.Helpers;

namespace Fuse.Tests.Services;

public class KumaMetricsServiceTests
{
    private static InMemoryFuseStore NewStore(IEnumerable<KumaIntegration>? integrations = null)
    {
        var snapshot = new Snapshot(
            Applications: Array.Empty<Application>(),
            DataStores: Array.Empty<DataStore>(),
            Platforms: Array.Empty<Platform>(),
            ExternalResources: Array.Empty<ExternalResource>(),
            Accounts: Array.Empty<Account>(),
            Identities: Array.Empty<Identity>(),
            Tags: Array.Empty<Tag>(),
            Environments: Array.Empty<EnvironmentInfo>(),
            KumaIntegrations: (integrations ?? Array.Empty<KumaIntegration>()).ToArray(),
                SecretProviders: Array.Empty<SecretProvider>(),
                SqlIntegrations: Array.Empty<SqlIntegration>(), Positions: Array.Empty<Position>(), ResponsibilityTypes: Array.Empty<ResponsibilityType>(), ResponsibilityAssignments: Array.Empty<ResponsibilityAssignment>(),
                SecurityContextHelper.Get
        );
        return new InMemoryFuseStore(snapshot with
        {
            AppSettings = new AppSettings(HealthCheckProvider: HealthCheckProvider.Kuma)
        });
    }

    [Fact]
    public void GetHealthStatus_NoData_ReturnsNull()
    {
        // Arrange
        var store = NewStore();
        var mockHttpClientFactory = new Mock<IHttpClientFactory>();
        var mockLogger = new Mock<ILogger<KumaMetricsService>>();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var service = new KumaMetricsService(mockLogger.Object, mockHttpClientFactory.Object, store, memoryCache);

        // Act
        var result = service.GetHealthStatus("http://example.com/health");

        // Assert
        Assert.Null(result);
    }

    [Theory]
    [InlineData("orders", "Orders {EU}", MonitorStatus.Down)]
    [InlineData("catalog", "Catalog \"West\" \\ QA", MonitorStatus.Up)]
    [InlineData("returns", "Returns, desk\n2", MonitorStatus.Maintenance)]
    public async Task MonitorLabels_KeepTheirFullNameAndStatus(string path, string name, MonitorStatus status)
    {
        const string metrics = """
            # TYPE monitor_status gauge
            monitor_status{monitor_name="Orders {EU}",monitor_url="https://warehouse.test/orders"} 0
            monitor_status{monitor_name="Catalog \"West\" \\ QA",monitor_url="https://warehouse.test/catalog"} 1
            monitor_status{monitor_url="https://warehouse.test/returns",monitor_name="Returns, desk\n2"} 3
            monitor_status{monitor_url="https://warehouse.test/control",monitor_name="Control"} 2
            """;
        var env = Guid.NewGuid();
        var source = new KumaIntegration(Guid.NewGuid(), "QA", [env], null, null,
            new Uri("https://kuma.test"), "test-key", DateTime.UtcNow, DateTime.UtcNow);
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(metrics) });
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("kuma-metrics")).Returns(() => new HttpClient(handler.Object));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var service = new KumaMetricsService(Mock.Of<ILogger<KumaMetricsService>>(),
            factory.Object, NewStore([source]), cache);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        await service.StartAsync(deadline.Token);
        try
        {
            while (service.GetHealthStatus("https://warehouse.test/control", env) is null)
                await Task.Delay(50, deadline.Token);
            Assert.Equal(MonitorStatus.Pending, service.GetHealthStatus("https://warehouse.test/control", env)!.Status);

            var reading = service.GetHealthStatus("https://warehouse.test/" + path, env);
            Assert.NotNull(reading);
            Assert.Equal(status, reading.Status);
            Assert.Equal(name, reading.MonitorName);
        }
        finally { await service.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task ParseMetricsResponse_ValidPrometheusFormat_ParsesCorrectly()
    {
        // Arrange
        var integration = new KumaIntegration(
            Id: Guid.NewGuid(),
            Name: "Test Kuma",
            EnvironmentIds: new List<Guid> { Guid.NewGuid() }.AsReadOnly(),
            PlatformId: null,
            AccountId: null,
            Uri: new Uri("http://kuma.example.com"),
            ApiKey: "test-key",
            CreatedAt: DateTime.UtcNow,
            UpdatedAt: DateTime.UtcNow
        );

        var store = NewStore(new[] { integration });

        var prometheusResponse = @"
# HELP monitor_status Monitor Status (1 = UP, 0= DOWN, 2= PENDING, 3= MAINTENANCE)
# TYPE monitor_status gauge
monitor_status{monitor_id=""1"",monitor_name=""fuse"",monitor_type=""http"",monitor_url=""http://fuse.ubuntu.lan"",monitor_hostname=""null"",monitor_port=""null""} 1
monitor_status{monitor_id=""2"",monitor_name=""api"",monitor_type=""http"",monitor_url=""http://api.example.com/health"",monitor_hostname=""null"",monitor_port=""null""} 0
monitor_status{monitor_name=""other"",monitor_url=""http://api.example.com/Health""} 1
monitor_status{monitor_name=""lower"",monitor_url=""http://api.example.com/health?svc=abc""} 0
monitor_status{monitor_name=""upper"",monitor_url=""http://api.example.com/health?svc=ABC""} 1
";

        var mockHttpMessageHandler = new Mock<HttpMessageHandler>();
        mockHttpMessageHandler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent(prometheusResponse)
            });

        var httpClient = new HttpClient(mockHttpMessageHandler.Object);
        var mockHttpClientFactory = new Mock<IHttpClientFactory>();
        mockHttpClientFactory.Setup(f => f.CreateClient("kuma-metrics")).Returns(httpClient);

        var mockLogger = new Mock<ILogger<KumaMetricsService>>();
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var service = new KumaMetricsService(mockLogger.Object, mockHttpClientFactory.Object, store, memoryCache);

        // Start service briefly to trigger metric fetch
        var cts = new CancellationTokenSource();
        var task = service.StartAsync(cts.Token);
        
        // Give it a moment to initialize and fetch
        await Task.Delay(TimeSpan.FromSeconds(6));
        
        // Act
        var healthStatus1 = service.GetHealthStatus("http://fuse.ubuntu.lan");
        var healthStatus2 = service.GetHealthStatus("http://api.example.com/health");

        // Stop the service
        cts.Cancel();
        try { await task; } catch { /* Expected on cancellation */ }

        // Assert
        Assert.NotNull(healthStatus1);
        Assert.Equal(MonitorStatus.Up, healthStatus1.Status);
        Assert.Equal("fuse", healthStatus1.MonitorName);

        Assert.NotNull(healthStatus2);
        Assert.Equal(MonitorStatus.Down, healthStatus2.Status);
        Assert.Equal("api", healthStatus2.MonitorName);
        Assert.Same(healthStatus1, service.GetHealthStatus("HTTP://FUSE.UBUNTU.LAN:80/"));
        Assert.Same(healthStatus2, service.GetHealthStatus("HTTP://API.EXAMPLE.COM:80/health#client"));
        Assert.Equal("other", service.GetHealthStatus("http://api.example.com/Health")?.MonitorName);
        Assert.Null(service.GetHealthStatus("http://api.example.com/HEALTH"));
        Assert.Null(service.GetHealthStatus("http://api.example.com/health/"));
        Assert.Equal(MonitorStatus.Down, service.GetHealthStatus("http://api.example.com/health?svc=abc")?.Status);
        Assert.Equal(MonitorStatus.Up, service.GetHealthStatus("http://api.example.com/health?svc=ABC")?.Status);
    }
}
