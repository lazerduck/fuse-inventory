using Fuse.Core.Responses;

namespace Fuse.Core.Areas.KumaIntegration;

public readonly record struct KumaHealthLookup(HealthStatusResponse? Status, bool FeedUnavailable = false);

public interface IKumaHealthService
{
    /// <summary>
    /// Gets a unique cached monitor assigned to the given environment.
    /// </summary>
    HealthStatusResponse? GetHealthStatus(string monitorUrl, Guid environmentId);

    /// <summary>Distinguishes a failed metrics poll from a feed without a matching monitor.</summary>
    KumaHealthLookup LookupMonitor(string monitorUrl, Guid environmentId) =>
        new(GetHealthStatus(monitorUrl, environmentId));
}
