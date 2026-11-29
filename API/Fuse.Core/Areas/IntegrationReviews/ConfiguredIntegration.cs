using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed record ConfiguredIntegration(string Provider, Guid Id, string Name)
{
    public static IReadOnlyList<ConfiguredIntegration> Visible(Snapshot snapshot, Func<string, bool> allows)
    {
        var rows = ReviewSources.All(snapshot).GroupBy(x => x.Provider)
            .Where(group => allows(group.Key + "integrations:read"))
            .SelectMany(group => group.Select(x => new ConfiguredIntegration(x.Provider, x.Id, x.Name))).ToList();
        if (allows(KumaIntegrationPermissions.ReadKey))
            rows.AddRange(snapshot.KumaIntegrations.Select(x => new ConfiguredIntegration("kuma", x.Id, x.Name ?? "Uptime Kuma")));
        if (allows(SecretProviderPermissions.ReadKey))
            rows.AddRange(snapshot.SecretProviders.Select(x => new ConfiguredIntegration(
                SecretProviderEndpointClassifier.IsAppConfigurationEndpoint(x.VaultUri) ? "appconfiguration" : "keyvault", x.Id, x.Name)));
        return rows.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id).ToArray();
    }
}
