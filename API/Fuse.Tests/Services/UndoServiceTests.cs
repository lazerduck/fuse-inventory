using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Services;
using Fuse.Tests.Helpers;
using Fuse.Tests.TestInfrastructure;
using Xunit;

namespace Fuse.Tests.Services;

public class UndoServiceTests
{
    [Fact]
    public async Task UndoChangeAsync_WhenVersionMissing_ReturnsNotFound()
    {
        var store = new InMemoryFuseStore();
        var versionService = new InMemoryVersionHistoryService();
        var audit = new FakeAuditService();
        var service = new UndoService(versionService, store, audit, new FakeCurrentUser());

        var result = await service.UndoChangeAsync(Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.ErrorType);
    }

    [Fact]
    public async Task UndoChangeAsync_RestoresPreviousVersion_AndLogsAudit()
    {
        var appId = Guid.NewGuid();
        var v1 = CreateApp(appId, "v1");
        var v2 = CreateApp(appId, "v2");

        var snapshot = new Snapshot(
            Applications: new[] { v2 },
            DataStores: Array.Empty<DataStore>(),
            Platforms: Array.Empty<Platform>(),
            ExternalResources: Array.Empty<ExternalResource>(),
            Accounts: Array.Empty<Account>(),
            Identities: Array.Empty<Identity>(),
            Tags: Array.Empty<Tag>(),
            Environments: Array.Empty<EnvironmentInfo>(),
            KumaIntegrations: Array.Empty<KumaIntegration>(),
            SecretProviders: Array.Empty<SecretProvider>(),
            SqlIntegrations: Array.Empty<SqlIntegration>(),
            Positions: Array.Empty<Position>(),
            ResponsibilityTypes: Array.Empty<ResponsibilityType>(),
            ResponsibilityAssignments: Array.Empty<ResponsibilityAssignment>(),
            Risks: Array.Empty<Risk>(),
            MessageBrokers: Array.Empty<MessageBroker>(),
            SecurityContext: SecurityContextHelper.Get,
            AppSettings: new AppSettings()
        );

        var store = new InMemoryFuseStore(snapshot);
        var versionService = new InMemoryVersionHistoryService();

        var v1Entry = CreateVersion(appId, EntityType.Application, 1, EntityExtractor.SerializeEntity(v1), AuditAction.ApplicationCreated);
        var v2Entry = CreateVersion(appId, EntityType.Application, 2, EntityExtractor.SerializeEntity(v2), AuditAction.ApplicationUpdated);
        versionService.Add(v1Entry);
        versionService.Add(v2Entry);

        var audit = new FakeAuditService();
        var service = new UndoService(versionService, store, audit, new FakeCurrentUser());

        var result = await service.UndoChangeAsync(v2Entry.Id);

        Assert.True(result.IsSuccess);
        var current = await store.GetAsync();
        var app = current.Applications.Single(a => a.Id == appId);
        Assert.Equal("v1", app.Version);
        Assert.Contains(audit.Logs, l => l.Action == AuditAction.ChangeReverted && l.EntityId == appId);
    }

    [Fact]
    public async Task UndoChangeAsync_ApplicationRestore_PreservesExternallyReferencedInstances()
    {
        var appId = Guid.NewGuid();
        var envId = Guid.NewGuid();
        var referencedInstanceId = Guid.NewGuid();
        var extraInstanceId = Guid.NewGuid();

        var referencedInstance = new ApplicationInstance(
            referencedInstanceId,
            envId,
            null,
            null,
            null,
            null,
            null,
            Array.Empty<ApplicationInstanceDependency>(),
            new HashSet<Guid>(),
            DateTime.UtcNow,
            DateTime.UtcNow);

        var extraInstance = new ApplicationInstance(
            extraInstanceId,
            envId,
            null,
            null,
            null,
            null,
            null,
            Array.Empty<ApplicationInstanceDependency>(),
            new HashSet<Guid>(),
            DateTime.UtcNow,
            DateTime.UtcNow);

        var oldAppVersion = new Application(
            Id: appId,
            Name: "Order Manager",
            Version: "1",
            Description: null,
            Owner: null,
            Notes: "old notes",
            Framework: "dotnet",
            RepositoryUri: null,
            Icon: null,
            TagIds: new HashSet<Guid>(),
            Instances: new[] { extraInstance },
            Pipelines: Array.Empty<ApplicationPipeline>(),
            CreatedAt: DateTime.UtcNow,
            UpdatedAt: DateTime.UtcNow);

        var currentAppVersion = oldAppVersion with
        {
            Notes = "new notes",
            Instances = new[] { referencedInstance, extraInstance },
            UpdatedAt = DateTime.UtcNow
        };

        var dependentApp = new Application(
            Id: Guid.NewGuid(),
            Name: "Dependent",
            Version: "1",
            Description: null,
            Owner: null,
            Notes: null,
            Framework: "dotnet",
            RepositoryUri: null,
            Icon: null,
            TagIds: new HashSet<Guid>(),
            Instances: new[]
            {
                new ApplicationInstance(
                    Guid.NewGuid(),
                    envId,
                    null,
                    null,
                    null,
                    null,
                    null,
                    new[]
                    {
                        new ApplicationInstanceDependency(
                            Guid.NewGuid(),
                            referencedInstanceId,
                            TargetKind.Application,
                            null,
                            DependencyAuthKind.None,
                            null,
                            null)
                    },
                    new HashSet<Guid>(),
                    DateTime.UtcNow,
                    DateTime.UtcNow)
            },
            Pipelines: Array.Empty<ApplicationPipeline>(),
            CreatedAt: DateTime.UtcNow,
            UpdatedAt: DateTime.UtcNow);

        var identity = new Identity(
            Id: Guid.NewGuid(),
            Name: "identity",
            Kind: IdentityKind.Custom,
            Notes: null,
            OwnerInstanceId: referencedInstanceId,
            Assignments: Array.Empty<IdentityAssignment>(),
            TagIds: new HashSet<Guid>(),
            CreatedAt: DateTime.UtcNow,
            UpdatedAt: DateTime.UtcNow);

        var snapshot = new Snapshot(
            Applications: new[] { currentAppVersion, dependentApp },
            DataStores: Array.Empty<DataStore>(),
            Platforms: Array.Empty<Platform>(),
            ExternalResources: Array.Empty<ExternalResource>(),
            Accounts: Array.Empty<Account>(),
            Identities: new[] { identity },
            Tags: Array.Empty<Tag>(),
            Environments: new[] { new EnvironmentInfo(envId, "env", null, new HashSet<Guid>()) },
            KumaIntegrations: Array.Empty<KumaIntegration>(),
            SecretProviders: Array.Empty<SecretProvider>(),
            SqlIntegrations: Array.Empty<SqlIntegration>(),
            Positions: Array.Empty<Position>(),
            ResponsibilityTypes: Array.Empty<ResponsibilityType>(),
            ResponsibilityAssignments: Array.Empty<ResponsibilityAssignment>(),
            Risks: Array.Empty<Risk>(),
            MessageBrokers: Array.Empty<MessageBroker>(),
            SecurityContext: SecurityContextHelper.Get,
            AppSettings: new AppSettings()
        );

        var store = new InMemoryFuseStore(snapshot);
        var versionService = new InMemoryVersionHistoryService();

        var v1Entry = CreateVersion(appId, EntityType.Application, 1, EntityExtractor.SerializeEntity(oldAppVersion), AuditAction.ApplicationUpdated);
        var v2Entry = CreateVersion(appId, EntityType.Application, 2, EntityExtractor.SerializeEntity(currentAppVersion), AuditAction.ApplicationUpdated);
        versionService.Add(v1Entry);
        versionService.Add(v2Entry);

        var service = new UndoService(versionService, store, new FakeAuditService(), new FakeCurrentUser());

        var result = await service.UndoChangeAsync(v2Entry.Id);

        Assert.True(result.IsSuccess);
        var app = (await store.GetAsync()).Applications.Single(a => a.Id == appId);
        Assert.Equal("old notes", app.Notes);
        Assert.Contains(app.Instances, i => i.Id == referencedInstanceId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstTrackedApplicationEditRetainsItsBaselineForComparisonAndUndo(bool delete)
    {
        var store = new InMemoryFuseStore();
        var app = CreateApp(Guid.NewGuid(), "1.0");
        var original = store.Current! with { Applications = [app] };
        var history = new InMemoryVersionHistoryService();
        var tracker = new SnapshotChangeTracker(history);
        tracker.Initialize(original);
        var edited = original with { Applications = delete ? [] : [app with { Version = "2.0" }] };
        await store.SaveAsync(edited);
        await tracker.OnSnapshotChangedAsync(edited);
        var entry = Assert.Single(await history.GetVersionsAsync(app.Id, EntityType.Application));
        var diff = new ApplicationChangeComparison(edited, _ => true).Compare(entry, entry.InitialApplicationSnapshot);
        Assert.Contains(new ApplicationChange("Version", "1.0", delete ? null : "2.0"), diff.Groups.Single().Changes);

        var service = new UndoService(history, store, new FakeAuditService(), new FakeCurrentUser());
        Assert.True((await service.UndoChangeAsync(entry.Id)).IsSuccess);
        Assert.Equal("1.0", Assert.Single(store.Current!.Applications).Version);
        Assert.NotEqual(app.Revision, Assert.Single(store.Current!.Applications).Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstTrackedIdentityEditRestoresTheExistingRecord(bool delete)
    {
        var now = DateTime.UtcNow;
        var store = new InMemoryFuseStore();
        var identity = new Identity(Guid.NewGuid(), "Support", IdentityKind.Custom, null, null, [], [], now, now);
        var original = store.Current! with { Identities = [identity] };
        var history = new InMemoryVersionHistoryService();
        var tracker = new SnapshotChangeTracker(history);
        tracker.Initialize(original);
        var edited = original with { Identities = delete ? [] : [identity with { Name = "Logistics" }] };
        await store.SaveAsync(edited);
        await tracker.OnSnapshotChangedAsync(edited);

        var entry = Assert.Single(await history.GetVersionsAsync(identity.Id, EntityType.Identity));
        var service = new UndoService(history, store, new FakeAuditService(), new FakeCurrentUser());
        Assert.True((await service.UndoChangeAsync(entry.Id)).IsSuccess);
        var restored = Assert.Single(store.Current!.Identities);
        Assert.Equal(identity.Id, restored.Id);
        Assert.Equal("Support", restored.Name);
    }

    [Fact]
    public async Task UndoLegacyEditWithNoBaselineCannotRemoveTheRecord()
    {
        var store = new InMemoryFuseStore();
        var app = CreateApp(Guid.NewGuid(), "2.0");
        await store.SaveAsync(store.Current! with { Applications = [app] });
        var history = new InMemoryVersionHistoryService();
        var edit = new EntityVersion(Guid.NewGuid(), app.Id, EntityType.Application, 1,
            EntityExtractor.SerializeEntity(app), DateTime.UtcNow, AuditAction.ApplicationUpdated, "tester", null, null);
        await history.SaveVersionAsync(edit);
        var audit = new FakeAuditService();

        var result = await new UndoService(history, store, audit, new FakeCurrentUser()).UndoChangeAsync(edit.Id);
        Assert.Equal(ErrorType.Validation, result.ErrorType);
        Assert.Equal(app, Assert.Single(store.Current!.Applications));
        Assert.Empty(audit.Logs);
    }

    [Fact]
    public async Task UndoExplicitCreationStillRemovesTheNewRecord()
    {
        var store = new InMemoryFuseStore();
        var app = CreateApp(Guid.NewGuid(), "1.0");
        await store.SaveAsync(store.Current! with { Applications = [app] });
        var history = new InMemoryVersionHistoryService();
        var created = new EntityVersion(Guid.NewGuid(), app.Id, EntityType.Application, 1,
            EntityExtractor.SerializeEntity(app), DateTime.UtcNow, AuditAction.ApplicationCreated, "tester", null, null);
        await history.SaveVersionAsync(created);

        var result = await new UndoService(history, store, new FakeAuditService(), new FakeCurrentUser())
            .UndoChangeAsync(created.Id);
        Assert.True(result.IsSuccess);
        Assert.Empty(store.Current!.Applications);
    }

    private static Application CreateApp(Guid id, string version)
    {
        return new Application(
            Id: id,
            Name: "Payments",
            Version: version,
            Description: null,
            Owner: null,
            Notes: null,
            Framework: "dotnet",
            RepositoryUri: null,
            Icon: null,
            TagIds: new HashSet<Guid>(),
            Instances: Array.Empty<ApplicationInstance>(),
            Pipelines: Array.Empty<ApplicationPipeline>(),
            CreatedAt: DateTime.UtcNow,
            UpdatedAt: DateTime.UtcNow
        );
    }

    private static EntityVersion CreateVersion(Guid entityId, EntityType type, int version, string? snapshot, AuditAction action)
    {
        return new EntityVersion(
            id: Guid.NewGuid(),
            entityId: entityId,
            entityType: type,
            version: version,
            entitySnapshot: snapshot,
            timestamp: DateTime.UtcNow,
            action: action,
            userName: "tester",
            userId: Guid.NewGuid(),
            changeDescription: null);
    }

    private sealed class InMemoryVersionHistoryService : IVersionHistoryService
    {
        private readonly List<EntityVersion> _versions = new();

        public void Add(EntityVersion version) => _versions.Add(version);

        public Task SaveVersionAsync(EntityVersion version, CancellationToken ct = default)
        {
            _versions.Add(version);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<EntityVersion>> GetVersionsAsync(Guid entityId, EntityType entityType, int? limit = null, CancellationToken ct = default)
        {
            IEnumerable<EntityVersion> query = _versions
                .Where(v => v.EntityId == entityId && v.EntityType == entityType)
                .OrderByDescending(v => v.Version);

            if (limit.HasValue)
                query = query.Take(limit.Value);

            return Task.FromResult((IReadOnlyList<EntityVersion>)query.ToList());
        }

        public Task<VersionHistoryResult> QueryAsync(VersionHistoryQuery query, CancellationToken ct = default)
        {
            IEnumerable<EntityVersion> filtered = _versions;

            if (query.EntityId.HasValue)
                filtered = filtered.Where(v => v.EntityId == query.EntityId.Value);
            if (query.EntityType.HasValue)
                filtered = filtered.Where(v => v.EntityType == query.EntityType.Value);

            var ordered = filtered.OrderByDescending(v => v.Timestamp).ToList();
            return Task.FromResult(new VersionHistoryResult(ordered, ordered.Count, query.Page, query.PageSize));
        }

        public Task<EntityVersion?> GetVersionByIdAsync(Guid versionId, CancellationToken ct = default)
            => Task.FromResult(_versions.FirstOrDefault(v => v.Id == versionId));

        public Task<EntityVersion?> GetLatestVersionAsync(Guid entityId, EntityType entityType, CancellationToken ct = default)
            => Task.FromResult(_versions.Where(v => v.EntityId == entityId && v.EntityType == entityType).OrderByDescending(v => v.Version).FirstOrDefault());

        public Task PruneOldVersionsAsync(Guid entityId, EntityType entityType, int keepCount, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PruneAllOldVersionsAsync(int keepCount, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
