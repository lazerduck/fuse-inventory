using Fuse.Core.Responses;

namespace Fuse.Core.Areas.KumaIntegration;

public interface IKumaHealthService
{
    /// <summary>
    /// Gets a unique cached monitor assigned to the given environment.
    /// </summary>
    HealthStatusResponse? GetHealthStatus(string monitorUrl, Guid environmentId);
}
