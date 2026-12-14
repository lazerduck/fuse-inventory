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
    private sealed record Feed(Uri Endpoint, DateTime UpdatedAt, Dictionary<string, HealthStatusResponse?>? Monitors);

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
        LookupMonitor(monitorUrl, environmentId).Status;

    public KumaHealthLookup LookupMonitor(string monitorUrl, Guid environmentId) =>
        Lookup(monitorUrl, environmentId);

    // Diagnostic URL-only lookups can only identify a single monitor across all feeds.
    public HealthStatusResponse? GetHealthStatus(string monitorUrl) => Lookup(monitorUrl, null).Status;

    private KumaHealthLookup Lookup(string monitorUrl, Guid? environmentId)
    {
        var url = NormalizeUrl(monitorUrl);
        var snapshot = _store.Current;
        if (url is null || snapshot?.AppSettings.HealthCheckProvider != HealthCheckProvider.Kuma ||
            !_cache.TryGetValue(_cacheKey, out Dictionary<Guid, Feed>? feeds) || feeds is null)
            return default;

        // A poll can complete after a source has been edited, moved or removed.
        HealthStatusResponse? match = null;
        var failed = false;
        foreach (var source in snapshot.KumaIntegrations)
        {
            if (environmentId is Guid id && !source.EnvironmentIds.Contains(id))
                continue;
            if (!feeds.TryGetValue(source.Id, out var feed) ||
                feed.Endpoint != source.Uri || feed.UpdatedAt != source.UpdatedAt)
                continue;
            if (feed.Monitors is null)
            {
                failed = true;
                continue;
            }
            if (!feed.Monitors.TryGetValue(url, out var candidate))
                continue;

            // Duplicate or overlapping monitors have no defined winner.
            if (candidate is null || match is not null)
                return default;
            match = candidate;
        }
        // A valid reading from another source is still usable.
        return new KumaHealthLookup(match, FeedUnavailable: failed && match is null);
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
            // Null denotes an unsuccessful poll. A valid feed with no monitors
            // produces an empty dictionary instead.
            feeds[integration.Id] = new Feed(integration.Uri, integration.UpdatedAt, null);
            try
            {
                using var client = _httpClientFactory.CreateClient("kuma-metrics");
                using var request = KumaMetricsRequest.Create(integration.Uri, integration.ApiKey);
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode ||
                    string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Failed to fetch metrics from {Uri}: {StatusCode}", request.RequestUri, response.StatusCode);
                    continue;
                }

                var content = await response.Content.ReadAsStringAsync(ct);
                if (!HasMonitorMetrics(content))
                {
                    _logger.LogWarning("No Kuma metric definitions or samples at {Uri}", request.RequestUri);
                    continue;
                }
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

    private static bool HasMonitorMetrics(string content)
    {
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            if (KumaMetricsRequest.IsMonitorMetric(line)) return true;
        }
        return false;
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
