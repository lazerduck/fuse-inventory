using System.Text.Json;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Relationships;
using Fuse.Core.Models;
using Fuse.Tests.TestInfrastructure;
using Xunit;

namespace Fuse.Tests.Services;

public class InventoryRelationshipTests
{
    private readonly Guid app = Guid.NewGuid(), instance = Guid.NewGuid(), env = Guid.NewGuid(), target = Guid.NewGuid();
    private readonly Guid account = Guid.NewGuid(), vault = Guid.NewGuid(), host = Guid.NewGuid(), database = Guid.NewGuid();
    private readonly Snapshot snapshot;

    public InventoryRelationshipTests()
    {
        var now = DateTime.UtcNow;
        snapshot = new InMemoryFuseStore().Current! with
        {
            Environments = [new(env, "Production", null, [])],
            Platforms = [new(host, "Server", null, null, PlatformKind.Server, [], null, [], now, now)],
            Applications = [
                new(app, "Store", null, null, "Commerce", null, null, null, null, [],
                    [new(instance, env, host, null, null, null, null, [
                        new(Guid.NewGuid(), target, TargetKind.Application, null, DependencyAuthKind.None, null, null),
                        new(Guid.NewGuid(), database, TargetKind.DataStore, null, DependencyAuthKind.Account, account, null)
                    ], [], now, now)], [], now, now),
                new(target, "Worker", null, null, null, null, null, null, null, [],
                    [new(Guid.NewGuid(), env, null, null, null, null, null, [], [], now, now)], [], now, now)
            ],
            DataStores = [new(database, "Orders", null, "SQL", env, host, new("https://hidden-connection.test"), [], now, now)],
            Accounts = [new(account, database, TargetKind.DataStore, AuthKind.UserPassword,
                new(SecretBindingKind.AzureKeyVault, null, new(vault, "hidden-secret", null)), "writer", null, [], [], now, now)],
            SecretProviders = [new(vault, "Vault", new("https://vault.test"), SecretProviderAuthMode.ClientSecret,
                new(null, null, "hidden-password"), SecretProviderCapabilities.Read, now, now)]
        };
    }

    [Fact]
    public void LinksAreBidirectionalByKeyAndResolveOnlyUniqueLegacyTargets()
    {
        var map = InventoryRelationships.Build(snapshot, _ => true);
        var targetInstance = snapshot.Applications[1].Instances[0];
        var edge = Assert.Single(map.Links, l => l.ResolvedFromApplication);
        Assert.Equal($"appi-{instance}", edge.Source);
        Assert.Equal($"appi-{targetInstance.Id}", edge.Target);
        Assert.Equal(target, edge.Dependency!.TargetId);
        Assert.Equal(2, map.Links.Count(l => l.Target == $"platform-{host}"));
        Assert.Contains(map.Links, l => l.Source == $"appi-{instance}" && l.Target == $"account-{account}");
        Assert.Contains(map.Links, l => l.Source == $"account-{account}" && l.Target == $"vault-{vault}");
        Assert.DoesNotContain("hidden-", JsonSerializer.Serialize(map));
        Assert.Empty(map.Warnings);
        var ambiguous = snapshot with { Applications = [snapshot.Applications[0],
            snapshot.Applications[1] with { Instances = [targetInstance, targetInstance with { Id = Guid.NewGuid() }] }] };
        var incomplete = InventoryRelationships.Build(ambiguous, _ => true);
        Assert.DoesNotContain(incomplete.Links, l => l.ResolvedFromApplication);
        Assert.Contains("multiple matching instances", Assert.Single(incomplete.Warnings));
        var noMatch = snapshot with { Applications = [snapshot.Applications[0],
            snapshot.Applications[1] with { Instances = [targetInstance with { EnvironmentId = Guid.NewGuid() }] }] };
        Assert.Contains("no instance", Assert.Single(InventoryRelationships.Build(noMatch, _ => true).Warnings));
        var removed = snapshot with { Applications = [snapshot.Applications[0]] };
        Assert.Contains("missing", Assert.Single(InventoryRelationships.Build(removed, _ => true).Warnings));
    }

    [Fact]
    public void ProvenanceRequiresBothPermissionsAndDoesNotCarryInspectionDetails()
    {
        var sourceId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var data = snapshot with {
            RedisIntegrations = [new(sourceId, "Source", database, new("redis://hidden-address"), "hidden-user", null, now, now)],
            Accounts = [snapshot.Accounts.Single() with { ImportedFrom = new("redis", sourceId, "hidden-scope", "hidden-db", "hidden-external-id") }]
        };
        var all = InventoryRelationships.Build(data, _ => true);
        var link = Assert.Single(all.Links, l => l.Type == RelationshipType.ImportedFrom);
        Assert.Equal($"account-{account}", link.Source);
        Assert.Equal($"integration-redis-{sourceId}", link.Target);
        Assert.DoesNotContain("hidden-", JsonSerializer.Serialize(all));
        foreach (var excluded in new[] { "accounts:read", "redisintegrations:read" })
            Assert.DoesNotContain(InventoryRelationships.Build(data, k => k != excluded).Links, l => l.Type == RelationshipType.ImportedFrom);
    }

    [Fact]
    public void RiskOwnershipAndApprovalAreDistinctAndRequireBothVisibleEndpoints()
    {
        var owner = Guid.NewGuid();
        var approver = Guid.NewGuid();
        var risk = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var data = snapshot with
        {
            Positions = [new(owner, "Technical owner", null, [], now, now), new(approver, "Change lead", null, [], now, now)],
            Risks = [new(risk, "Single node", null, RiskImpact.High, RiskLikelihood.Low, RiskStatus.Identified,
                owner, approver, "DataStore", database, null, null, null, [], null, now, now)]
        };
        var visible = InventoryRelationships.Build(data, _ => true);
        Assert.Contains(visible.Links, l => l.Source == $"position-{owner}" && l.Target == $"risk-{risk}" && l.Type == RelationshipType.OwnsRisk);
        Assert.Contains(visible.Links, l => l.Source == $"position-{approver}" && l.Target == $"risk-{risk}" && l.Type == RelationshipType.RiskApproverFor);
        Assert.Contains(visible.Links, l => l.Source == $"risk-{risk}" && l.Target == $"ds-{database}" && l.Type == RelationshipType.Affects);

        var withoutPositions = InventoryRelationships.Build(data, k => k != "positions:read");
        Assert.DoesNotContain(owner.ToString(), JsonSerializer.Serialize(withoutPositions));
        Assert.DoesNotContain(approver.ToString(), JsonSerializer.Serialize(withoutPositions));
        Assert.Single(withoutPositions.Links, l => l.Type == RelationshipType.Affects);
        var withoutRisks = InventoryRelationships.Build(data, k => k != "risks:read");
        Assert.DoesNotContain(risk.ToString(), JsonSerializer.Serialize(withoutRisks));
        var unassigned = data with { Risks = [data.Risks.Single() with { ApproverPositionId = null }] };
        Assert.DoesNotContain(InventoryRelationships.Build(unassigned, _ => true).Links, l => l.Type == RelationshipType.RiskApproverFor);
    }

    [Fact]
    public void RestrictedCallersCannotLearnAboutHiddenTargetsOrAuthenticationReferences()
    {
        var map = InventoryRelationships.Build(snapshot, k => k is ApplicationPermissions.ReadKey or DataStorePermissions.ReadKey);
        var json = JsonSerializer.Serialize(map);
        foreach (var hidden in new[] { account, vault, host, env }) Assert.DoesNotContain(hidden.ToString(), json);
        Assert.DoesNotContain("writer", json);
        Assert.Null(Assert.Single(map.Links, l => l.Target == $"ds-{database}").Dependency!.AccountId);
        var apps = InventoryRelationships.Build(snapshot, k => k == ApplicationPermissions.ReadKey);
        Assert.DoesNotContain(database.ToString(), JsonSerializer.Serialize(apps));
        Assert.Empty(apps.Warnings);
        var targets = InventoryRelationships.Build(snapshot, k => k == DataStorePermissions.ReadKey);
        Assert.Empty(targets.Links);
        Assert.Single(targets.Resources);
    }
}
