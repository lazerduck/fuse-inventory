using System.Text.RegularExpressions;
using Fuse.Core.Interfaces;
using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Responses;
using Fuse.Core.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;

namespace Fuse.Core.Services;

public class KumaMetricsService : BackgroundService, IKumaHealthService
{
    private readonly ILogger<KumaMetricsService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IFuseStore _store;
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _updateInterval = TimeSpan.FromMinutes(1);
    private readonly TimeSpan _ttl;
    private readonly object _cacheKey = new();
    private sealed record Feed(Uri Endpoint, DateTime UpdatedAt, Dictionary<string, HealthStatusResponse?> Monitors);

    public KumaMetricsService(
        ILogger<KumaMetricsService> logger,
        IHttpClientFactory httpClientFactory,
        IFuseStore store,
        IMemoryCache cache)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _store = store;
        _cache = cache;
        _ttl = TimeSpan.FromTicks(_updateInterval.Ticks * 2);
    }

    public HealthStatusResponse? GetHealthStatus(string monitorUrl, Guid environmentId) =>
        Lookup(monitorUrl, environmentId);

    // Diagnostic URL-only lookups can only identify a single monitor across all feeds.
    public HealthStatusResponse? GetHealthStatus(string monitorUrl) => Lookup(monitorUrl, null);

    private HealthStatusResponse? Lookup(string monitorUrl, Guid? environmentId)
    {
        var url = NormalizeUrl(monitorUrl);
        var snapshot = _store.Current;
        if (url is null || snapshot?.AppSettings.HealthCheckProvider != HealthCheckProvider.Kuma ||
            !_cache.TryGetValue(_cacheKey, out Dictionary<Guid, Feed>? feeds) || feeds is null)
            return null;

        // Check the current assignment on every read. A poll can complete after
        // a connection has been removed, edited or assigned to another environment.
        HealthStatusResponse? match = null;
        foreach (var source in snapshot.KumaIntegrations)
        {
            if (environmentId is Guid id && !source.EnvironmentIds.Contains(id))
                continue;
            if (!feeds.TryGetValue(source.Id, out var feed) ||
                feed.Endpoint != source.Uri || feed.UpdatedAt != source.UpdatedAt ||
                !feed.Monitors.TryGetValue(url, out var candidate))
                continue;

            // Neither duplicate monitors nor overlapping integrations have a
            // defined winner. Do not let response order decide the result.
            if (candidate is null || match is not null)
                return null;
            match = candidate;
        }
        return match;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Kuma Metrics Service starting...");

        // Wait a bit on startup to let other services initialize
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await UpdateMetricsAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating Kuma metrics");
            }

            await Task.Delay(_updateInterval, stoppingToken);
        }

        _logger.LogInformation("Kuma Metrics Service stopping.");
    }

    private async Task UpdateMetricsAsync(CancellationToken ct)
    {
        var snapshot = await _store.GetAsync(ct);
        if (snapshot.AppSettings.HealthCheckProvider != HealthCheckProvider.Kuma)
        {
            _logger.LogDebug("Kuma health provider is not selected");
            return;
        }
        var integrations = snapshot.KumaIntegrations;

        if (!integrations.Any())
        {
            _logger.LogDebug("No Kuma integrations configured");
            return;
        }

        _logger.LogDebug("Updating metrics for {Count} Kuma integration(s)", integrations.Count);

        var feeds = new Dictionary<Guid, Feed>();
        foreach (var integration in integrations)
        {
            try
            {
                using var client = _httpClientFactory.CreateClient("kuma-metrics");
                using var request = KumaMetricsRequest.Create(integration.Uri, integration.ApiKey);
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Failed to fetch metrics from {Uri}: {StatusCode}", request.RequestUri, response.StatusCode);
                    continue;
                }

                var content = await response.Content.ReadAsStringAsync(ct);
                feeds[integration.Id] = new Feed(integration.Uri, integration.UpdatedAt, ParseMetrics(content));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Failed to fetch metrics from {Uri}", integration.Uri);
            }
        }

        // Publish the whole poll together, including removals. Readers never see
        // a partial set where a second source has not yet been considered.
        _cache.Set(_cacheKey, feeds, _ttl);
    }

    // Only the final brace ends the label set. A monitor name can contain
    // braces and commas, and Prometheus escapes quotes, backslashes and LF.
    private static readonly Regex StatusSample = new(
        @"^monitor_status\{(?<labels>[^\r\n]*)\}[ \t]+(?<status>[0-3])(?:\.0+)?(?:[ \t]+\d+)?[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.NonBacktracking);

    private static readonly Regex MonitorLabel = new(
        """(?:^|,)[ \t]*(?<key>monitor_name|monitor_url)="(?<value>(?:[^"\\]|\\["\\n])*)"[ \t]*""",
        RegexOptions.NonBacktracking);

    private static Dictionary<string, HealthStatusResponse?> ParseMetrics(string metricsContent)
    {
        var monitors = new Dictionary<string, HealthStatusResponse?>(StringComparer.Ordinal);
        var now = DateTime.UtcNow;

        foreach (Match sample in StatusSample.Matches(metricsContent))
        {
            string? url = null;
            string? name = null;
            foreach (Match label in MonitorLabel.Matches(sample.Groups["labels"].Value))
            {
                var value = Regex.Unescape(label.Groups["value"].Value);
                if (label.Groups["key"].Value == "monitor_url")
                    url = NormalizeUrl(value);
                else
                    name = value;
            }

            if (url is null || string.IsNullOrEmpty(name))
                continue;

            var status = (MonitorStatus)(sample.Groups["status"].ValueSpan[0] - '0');
            if (!monitors.TryAdd(url, new HealthStatusResponse(url, status, name, now)))
                monitors[url] = null;
        }
        return monitors;
    }

    private static string? NormalizeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        // HTTP normalises scheme, host and default port. Path and query are
        // case-sensitive and the fragment is never sent to the server.
        return uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
    }
}
