using System.Text.Json;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Models;
using Fuse.Tests.TestInfrastructure;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class ConfiguredIntegrationTests
{
    [Fact]
    public void CatalogListsOnlyReadableConnectionsWithoutSecretsOrConnectionDetails()
    {
        var sql = new SqlIntegration(Guid.NewGuid(), "Orders", Guid.NewGuid(), "Server=internal;Password=hidden", null, SqlPermissions.Read, default, default);
        var kuma = new KumaIntegration(Guid.NewGuid(), "Monitors", [], null, null, new("https://internal.example"), "hidden", default, default);
        var vault = new SecretProvider(Guid.NewGuid(), "Vault", new("https://internal.vault.azure.net"), SecretProviderAuthMode.ClientSecret,
            new("tenant", "client", "hidden"), SecretProviderCapabilities.Read, default, default);
        var configuration = vault with { Id = Guid.NewGuid(), Name = "App settings", VaultUri = new("https://internal.azconfig.io") };
        var snapshot = new InMemoryFuseStore().Current! with { SqlIntegrations = [sql], KumaIntegrations = [kuma], SecretProviders = [vault, configuration] };

        Assert.Empty(ConfiguredIntegration.Visible(snapshot, key => key == "integrationreviews:read"));
        Assert.Equal("Orders", Assert.Single(ConfiguredIntegration.Visible(snapshot, key => key == "sqlintegrations:read")).Name);
        Assert.Equal("Monitors", Assert.Single(ConfiguredIntegration.Visible(snapshot, key => key == "kumaintegrations:read")).Name);
        var providers = ConfiguredIntegration.Visible(snapshot, key => key == "secretproviders:read");
        Assert.Equal(new[] { "appconfiguration", "keyvault" }, providers.Select(row => row.Provider));
        var json = JsonSerializer.Serialize(ConfiguredIntegration.Visible(snapshot, _ => true));
        Assert.DoesNotContain("internal", json);
        Assert.DoesNotContain("hidden", json);
    }
}
