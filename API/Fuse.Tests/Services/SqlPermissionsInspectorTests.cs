using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Responses;
using Fuse.Core.Services;
using Fuse.Tests.Helpers;
using Fuse.Tests.TestInfrastructure;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public class SqlPermissionsInspectorTests
{
    private static InMemoryFuseStore NewStore(
        IEnumerable<SqlIntegration>? integrations = null,
        IEnumerable<DataStore>? dataStores = null,
        IEnumerable<Account>? accounts = null)
    {
        var snapshot = new Snapshot(
            Applications: Array.Empty<Application>(),
            DataStores: (dataStores ?? Array.Empty<DataStore>()).ToArray(),
            Platforms: Array.Empty<Platform>(),
            ExternalResources: Array.Empty<ExternalResource>(),
            Accounts: (accounts ?? Array.Empty<Account>()).ToArray(),
            Identities: Array.Empty<Identity>(),
            Tags: Array.Empty<Tag>(),
            Environments: Array.Empty<EnvironmentInfo>(),
            KumaIntegrations: Array.Empty<KumaIntegration>(),
            SecretProviders: Array.Empty<SecretProvider>(),
            SqlIntegrations: (integrations ?? Array.Empty<SqlIntegration>()).ToArray(), 
            Positions: Array.Empty<Position>(), 
            ResponsibilityTypes: Array.Empty<ResponsibilityType>(), 
            ResponsibilityAssignments: Array.Empty<ResponsibilityAssignment>(), 
            SecurityContextHelper.Get
        );
        return new InMemoryFuseStore(snapshot);
    }

    [Fact]
    public async Task GetAccountStatusAsync_InSync_Works()
    {
        var dsId = Guid.NewGuid();
        var intId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var ds = new DataStore(dsId, "DS1", null, "sql", Guid.NewGuid(), null, null, new HashSet<Guid>(), DateTime.UtcNow, DateTime.UtcNow);
        var integration = new SqlIntegration(intId, "SQL1", dsId, "Server=test;", null, SqlPermissions.Read, DateTime.UtcNow, DateTime.UtcNow);
        var account = new Account(
            accountId,
            dsId,
            TargetKind.DataStore,
            AuthKind.UserPassword,
            new SecretBinding(SecretBindingKind.PlainReference, "secret", null),
            "testuser",
            null,
            new List<Grant>
            {
                new Grant(Guid.NewGuid(), "TestDB", null, new HashSet<Privilege> { Privilege.Select })
            },
            new HashSet<Guid>(),
            DateTime.UtcNow,
            DateTime.UtcNow
        );

        var store = NewStore(integrations: new[] { integration }, dataStores: new[] { ds }, accounts: new[] { account });
        var mockInspector = new Mock<IAccountSqlInspector>();
        mockInspector
            .Setup(i => i.GetPrincipalPermissionsAsync(It.IsAny<SqlIntegration>(), "testuser", It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, new SqlPrincipalPermissions("testuser", true, new List<SqlActualGrant>
            {
                new SqlActualGrant("TestDB", null, new HashSet<Privilege> { Privilege.Select })
            }), null));

        var facade = new SqlPermissionsInspector(mockInspector.Object);
        var status = await facade.GetAccountStatusAsync(account, integration, store.Current!, CancellationToken.None);

        Assert.Equal(SyncStatus.InSync, status.Status);
        Assert.Equal(intId, status.SqlIntegrationId);
        Assert.Equal(accountId, status.AccountId);
    }

    [Fact]
    public async Task GetOverviewAsync_ParsesOrphans()
    {
        var dsId = Guid.NewGuid();
        var intId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var ds = new DataStore(dsId, "DS1", null, "sql", Guid.NewGuid(), null, null, new HashSet<Guid>(), DateTime.UtcNow, DateTime.UtcNow);
        var integration = new SqlIntegration(intId, "SQL1", dsId, "Server=test;", null, SqlPermissions.Read, DateTime.UtcNow, DateTime.UtcNow);
        var account = new Account(
            accountId,
            dsId,
            TargetKind.DataStore,
            AuthKind.UserPassword,
            new SecretBinding(SecretBindingKind.PlainReference, "secret", null),
            "managed",
            null,
            new List<Grant>(),
            new HashSet<Guid>(),
            DateTime.UtcNow,
            DateTime.UtcNow
        );

        var store = NewStore(integrations: new[] { integration }, dataStores: new[] { ds }, accounts: new[] { account });
        var mockInspector = new Mock<IAccountSqlInspector>();
        mockInspector
            .Setup(i => i.GetAllPrincipalNamesAsync(It.IsAny<SqlIntegration>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, new List<string> { "managed", "orphan" }, null));

        // The batch overview query now uses GetPrincipalPermissionsBatchAsync for managed principals
        mockInspector
            .Setup(i => i.GetPrincipalPermissionsBatchAsync(It.IsAny<SqlIntegration>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .Returns(async (SqlIntegration sqlIntegration, IReadOnlyList<string> principalNames, CancellationToken ct) =>
            {
                var map = new Dictionary<string, SqlPrincipalPermissions>(StringComparer.OrdinalIgnoreCase);
                foreach (var name in principalNames)
                {
                    if (name == "managed")
                    {
                        map[name] = new SqlPrincipalPermissions(name, true, new List<SqlActualGrant>());
                    }
                    else
                    {
                        map[name] = new SqlPrincipalPermissions(name, false, Array.Empty<SqlActualGrant>());
                    }
                }
                return (true, map, (string?)null);
            });

        // Orphan batch query also uses the batch method
        mockInspector
            .Setup(i => i.GetPrincipalPermissionsBatchAsync(It.IsAny<SqlIntegration>(), It.Is<IReadOnlyList<string>>(l => l.Count == 1 && l[0] == "orphan"), It.IsAny<CancellationToken>()))
            .ReturnsAsync((true, new Dictionary<string, SqlPrincipalPermissions>(StringComparer.OrdinalIgnoreCase)
            {
                ["orphan"] = new SqlPrincipalPermissions("orphan", true, new List<SqlActualGrant>())
            }, null));

        var facade = new SqlPermissionsInspector(mockInspector.Object);
        var overview = await facade.GetOverviewAsync(integration, store.Current!, CancellationToken.None);

        Assert.Equal(intId, overview.IntegrationId);
        Assert.Single(overview.OrphanPrincipals);
        Assert.Equal("orphan", overview.OrphanPrincipals[0].PrincipalName);
        Assert.Equal(1, overview.Summary.OrphanPrincipalCount);
    }

    [Theory]
    [InlineData("names")]
    [InlineData("batch")]
    [InlineData("missing-row")]
    [InlineData("empty")]
    public async Task DiscoveryDistinguishesMissingEvidenceFromAnEmptyServer(string mode)
    {
        var integration = new SqlIntegration(Guid.NewGuid(), "Reporting", Guid.NewGuid(),
            "Server=test;", null, SqlPermissions.Read, DateTime.UtcNow, DateTime.UtcNow);
        var store = NewStore(integrations: [integration]);
        var inspector = new Mock<IAccountSqlInspector>(MockBehavior.Strict);
        IReadOnlyList<string> names = mode is "batch" or "missing-row" ? ["reporting"] : [];
        inspector.Setup(i => i.GetAllPrincipalNamesAsync(integration, It.IsAny<CancellationToken>()))
            .ReturnsAsync((mode != "names", names, mode == "names" ? "offline" : null));
        if (names.Count > 0)
        {
            inspector.Setup(i => i.GetPrincipalPermissionsBatchAsync(integration,
                    It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((mode != "batch", new Dictionary<string, SqlPrincipalPermissions>(), null));
        }

        var overview = await new SqlPermissionsInspector(inspector.Object).GetOverviewAsync(integration, store.Current!);
        inspector.VerifyAll();
        Assert.Empty(overview.OrphanPrincipals);
        if (mode == "empty") Assert.Null(overview.ErrorMessage);
        else Assert.Contains("inventory", overview.ErrorMessage);
    }
}
