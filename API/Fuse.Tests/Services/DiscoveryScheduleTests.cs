using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Areas.KeycloakIntegration;
using Fuse.Core.Areas.MongoDbIntegration;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.RedisIntegration;
using Fuse.Core.Areas.Relationships;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Configs;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Responses;
using Fuse.Data.Stores;
using Fuse.Tests.TestInfrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class DiscoveryScheduleTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock clock = new();
    private readonly InMemoryFuseStore store = new();
    private readonly FakeAuditService audit = new();
    private readonly Mock<IRabbitMqIntegrationService> rabbit = new();
    private readonly Mock<IPostgreSqlIntegrationService> postgres = new();
    private readonly Mock<IServiceBusIntegrationService> serviceBus = new();
    private readonly Mock<IClientActivityReader> activity = new();
    private readonly Guid connection = Guid.NewGuid(), target = Guid.NewGuid(), instance = Guid.NewGuid();
    private readonly Guid environment = Guid.NewGuid(), owner = Guid.NewGuid();
    private readonly ReviewImportService imports;
    private readonly DiscoveryScheduleService service;
    private string provider = "rabbitmq", coverage = "complete", activityStatus = "visible";
    private ClientSignal[] signals = [new("orders", "Order_Worker"), new("orders", "order-worker")];
    private bool exists = true;
    private int activityReads;
    private Guid trusted;
    private DiscoverySchedule Plan => Assert.Single(store.Current!.DiscoverySchedules);
    private DiscoveryFinding Row => Assert.Single(Plan.Findings);
    private ApplicationInstance Instance => store.Current!.Applications[0].Instances[0];
    private static bool Allow(Snapshot _, string key) => true;

    public DiscoveryScheduleTests()
    {
        var current = Mock.Of<ICurrentUser>(u => u.UserName == "manager" && u.UserId == owner && u.IsAuthenticated);
        imports = new(store, audit, current, postgres.Object, Mock.Of<IRedisIntegrationService>(), Mock.Of<IMongoDbIntegrationService>(),
            rabbit.Object, Mock.Of<IKeycloakIntegrationService>(), serviceBus.Object, activity.Object);
        service = new(store, imports, current, audit, clock, NullLogger<DiscoveryScheduleService>.Instance);
        rabbit.Setup(r => r.DiscoverAsync(connection, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Result<RabbitMqDiscoveryResponse>.Success(new(connection, clock.Now.UtcDateTime, "east", "connected", coverage,
                "complete", "denied", exists ? [new("orders", "queues", "east", "classic")] : [], [], ["publisher"], [], [], [])));
        postgres.Setup(p => p.DiscoverAsync(connection, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Result<PostgreSqlDiscoveryResponse>.Success(new(connection, clock.Now.UtcDateTime, "sales", "connected", coverage,
                "denied", "denied", exists ? [new("orders", true, false, false, false, false, false, true, [])] : [], [], [], [], [])));
        activity.Setup(a => a.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => { activityReads++; return new ClientActivity(activityStatus, signals); });
    }

    private async Task Seed(string kind = "rabbitmq", bool existing = true)
    {
        provider = kind;
        var now = clock.Now.UtcDateTime;
        var app = new Application(Guid.NewGuid(), "Order Worker", null, null, null, null, null, null, null, [],
            [new(instance, environment, null, null, null, null, null, [], [], now, now)], [], now, now);
        await store.UpdateAsync(s => s with {
            Applications = [app], Environments = [new(environment, "Test", null, [])],
            SecurityContext = s.SecurityContext with {
                Posture = SecurityPosture.FullyRestricted,
                Users = [new(owner, "manager", "test-hash", "test-salt", true, [], now, now)]
            },
            MessageBrokers = [new(target, "Primary", null, "RabbitMQ", environment, null, [], now, now)],
            RabbitMqIntegrations = kind != "rabbitmq" ? [] :
                [new(connection, "Broker", target, "east", new("https://broker.test"), "reader", null, now, now)],
            DataStores = kind != "postgresql" ? [] :
                [new(target, "Sales", null, "PostgreSQL", environment, null, null, [], now, now)],
            PostgreSqlIntegrations = kind != "postgresql" ? [] :
                [new(connection, "Orders", target, new("postgresql://db.test/sales"), "reader", null, now, now)]
        });
        if (!existing) return;
        var item = (await imports.DiscoverAsync(provider, connection, default)).Single(i => i.Name == "orders");
        var preview = (await imports.PreviewAsync(new(provider, connection, item), default)).Value!;
        trusted = (await imports.ApplyAsync(preview, default)).Value!.InventoryId;
    }

    private SaveDiscoverySchedule Settings(int after = 0, int minutes = 15, bool include = false) =>
        new(provider, connection, minutes, include, AutoAcceptAfter: after, TrustedIds: after == 0 ? [] : [trusted],
            ExpectedRevision: store.Current!.DiscoverySchedules.SingleOrDefault()?.Revision);

    private async Task Save(int after = 0, int minutes = 15, bool include = false)
    {
        var result = await service.SaveAsync(Settings(after, minutes, include), Allow, default);
        Assert.True(result.IsSuccess, result.Error);
    }

    private async Task Scan(bool scheduled = true)
    {
        if (scheduled && Plan.NextRun > clock.Now) clock.Now = Plan.NextRun.Value;
        var result = scheduled ? await service.RunDueAsync(Plan.Id, Plan.Revision, default)
            : await service.RunNowAsync(Plan.Id, Plan.Revision, Allow, default);
        Assert.True(result.IsSuccess, result.Error);
    }

    private ImportSelection Proposal() => new(provider, connection, Row.Candidate.Item, instance, DependencyInteraction.Consumes,
        RequireEvidence: true, FindingId: Row.Id, FindingRevision: Row.Revision);

    [Theory]
    [InlineData("rabbitmq")]
    [InlineData("postgresql")]
    public async Task TwoScheduledScansAndFreshVerificationAddJustOneDependency(string kind)
    {
        await Seed(kind);
        await Save(2);
        await Scan();
        var id = Row.Id;
        Assert.Equal(1, Row.Consecutive);
        Assert.Equal(2, Row.Link!.Observations);
        Assert.Empty(Instance.Dependencies);
        Assert.False((await service.RunDueAsync(Plan.Id, Plan.Revision, default)).IsSuccess);
        await Scan(false);
        await Scan(false);
        Assert.Equal(1, Row.Consecutive);
        Assert.Equal(id, Row.Id);
        Assert.Empty(Instance.Dependencies);
        await Scan();
        Assert.Equal(5, activityReads);
        Assert.Equal(DiscoveryDecision.AutoAccepted, Row.Decision);
        Assert.NotNull(Row.DecidedAt);
        Assert.Equal(2, Row.Consecutive);
        var dep = Assert.Single(Instance.Dependencies);
        Assert.Equal(trusted, kind == "rabbitmq" ? dep.ChannelId : dep.AccountId);
        Assert.Equal(kind == "rabbitmq" ? DependencyInteraction.Consumes : DependencyInteraction.DependsOn, dep.Interaction);
        Assert.NotNull(dep.DiscoveryConfirmedAt);
        Assert.Equal(dep.Id, Row.DependencyId);
        var link = Assert.Single(InventoryRelationships.Build(store.Current!, _ => true).Links, x => x.DependencyId == dep.Id && x.Dependency is not null);
        Assert.Equal(Row.Id, link.Discovery!.FindingId);
        Assert.True(link.Discovery.Automatic);
        foreach (var denied in new[] { kind + "integrations:read", IntegrationReviewPermissions.ReadKey, IntegrationReviewPermissions.ImportKey })
            Assert.DoesNotContain(InventoryRelationships.Build(store.Current!, key => key != denied).Links, x => x.Discovery is not null);
        await Scan();
        Assert.Single(Instance.Dependencies);
        var log = Assert.Single(audit.Logs, l => l.Action == AuditAction.DiscoveryLinkAutoAccepted);
        Assert.Equal(owner, log.UserId);
        Assert.Contains(id.ToString(), log.ChangeDetails);
        Assert.DoesNotContain("Order_Worker", log.ChangeDetails);
        Assert.Equal(DiscoveryDecision.AutoAccepted, Row.Decision);
    }

    [Fact]
    public async Task ManualQueueBindsSelectionAndCommitsDecisionWithLink()
    {
        await Seed(existing: false);
        await Save(minutes: 0);
        Assert.Null(Plan.NextRun);
        await Scan(false);
        var selection = Proposal();
        Assert.False((await imports.PreviewAsync(selection with { RequireEvidence = false }, default)).IsSuccess);
        Assert.False((await imports.PreviewAsync(selection with { FindingRevision = null }, default)).IsSuccess);
        Assert.False((await imports.PreviewAsync(selection with { InstanceId = null }, default)).IsSuccess);
        var preview = (await imports.PreviewAsync(selection, default)).Value!;
        await Scan(false);
        Assert.False((await imports.ApplyAsync(preview, default)).IsSuccess);
        Assert.Empty(Instance.Dependencies);
        preview = (await imports.PreviewAsync(Proposal(), default)).Value!;
        Assert.True((await imports.ApplyAsync(preview, default)).IsSuccess);
        Assert.Equal(DiscoveryDecision.Accepted, Row.Decision);
        Assert.NotNull(Row.Candidate.InventoryId);
        Assert.False((await imports.ApplyAsync(preview, default)).IsSuccess);
        Assert.Single(Instance.Dependencies);
        Assert.Single(store.Current!.MessageBrokers[0].Queues!);
    }

    [Fact]
    public async Task DismissalInvalidatesAPreviewSurvivesDisappearanceAndCanBeReopened()
    {
        await Seed();
        await Save(2);
        await Scan();
        var preview = (await imports.PreviewAsync(Proposal(), default)).Value!;
        var revision = Row.Revision;
        Assert.True((await service.DecideAsync(Row.Id, new(revision, true), Allow, default)).IsSuccess);
        Assert.False((await imports.ApplyAsync(preview, default)).IsSuccess);
        Assert.False((await service.DecideAsync(Row.Id, new(revision, false), Allow, default)).IsSuccess);
        signals = [];
        await Scan();
        Assert.False(Row.Current);
        signals = [new("orders", "Order Worker")];
        await Scan();
        await Scan();
        Assert.Equal(DiscoveryDecision.Dismissed, Row.Decision);
        Assert.True((await service.DecideAsync(Row.Id, new(Row.Revision, false), Allow, default)).IsSuccess);
        await Scan();
        await Scan();
        Assert.Equal(DiscoveryDecision.Pending, Row.Decision);
        Assert.True(Row.ManualOnly);
        Assert.Empty(Instance.Dependencies);
    }

    [Theory]
    [InlineData("limited inventory")]
    [InlineData("limited activity")]
    [InlineData("missing signal")]
    [InlineData("shared login")]
    [InlineData("unnamed client")]
    [InlineData("multiple logins")]
    [InlineData("ambiguous")]
    [InlineData("no access")]
    [InlineData("timeout")]
    public async Task IncompleteOrAmbiguousScanBreaksContinuityAndPreservesHistory(string fault)
    {
        await Seed("postgresql");
        await Save(2);
        await Scan();
        var original = Row;
        var apps = store.Current!.Applications;
        switch (fault)
        {
            case "limited inventory": coverage = "limited"; break;
            case "limited activity": activityStatus = "limited"; break;
            case "missing signal": signals = []; break;
            case "shared login": signals = [.. signals, new("orders", "other")]; break;
            case "unnamed client": signals = [.. signals, new("orders", "")]; break;
            case "multiple logins": signals = [.. signals, new("other", "order worker")]; break;
            case "no access": activityStatus = "denied"; break;
            case "timeout": exists = false; coverage = "unavailable"; break;
            case "ambiguous":
                await store.UpdateAsync(s => s with { Applications = [apps[0] with {
                    Instances = [Instance, Instance with { Id = Guid.NewGuid() }] }] });
                break;
        }
        await Scan();
        Assert.Equal(0, Row.Consecutive);
        Assert.Equal(original.Id, Row.Id);
        Assert.Equal(original.FirstSeen, Row.FirstSeen);
        Assert.Empty(Instance.Dependencies);
        Assert.Single(store.Current!.Accounts);
        Assert.NotNull(Plan.LastComplete);
        coverage = "complete";
        exists = true;
        activityStatus = "visible";
        signals = [new("orders", "order worker")];
        await store.UpdateAsync(s => s with { Applications = apps });
        await Scan();
        Assert.Equal(1, Row.Consecutive);
        Assert.Empty(Instance.Dependencies);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("renamed")]
    [InlineData("shared")]
    [InlineData("revoked")]
    [InlineData("reconfigured")]
    [InlineData("dismissed")]
    [InlineData("removed")]
    public async Task AutomaticApprovalRechecksActivityAndAuthorityEvenAfterAQualifyingScan(string change)
    {
        await Seed();
        await Save(2);
        await Scan();
        activity.Setup(a => a.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()))
            .Returns(async () => {
                if (++activityReads == 3)
                {
                    switch (change)
                    {
                        case "timeout": throw new TimeoutException();
                        case "renamed": return new ClientActivity("visible", [new("orders", "other")]);
                        case "shared": return new ClientActivity("visible", [.. signals, new("orders", "other")]);
                        case "revoked": await DisableUser(); break;
                        case "reconfigured": await Save(); break;
                        case "dismissed": await service.DecideAsync(Row.Id, new(Row.Revision, true), Allow, default); break;
                        case "removed": await service.RemoveAsync(Plan.Id, Plan.Revision, Allow, default); break;
                    }
                }
                return new ClientActivity("visible", signals);
            });
        await Scan();
        Assert.Equal(3, activityReads);
        Assert.Empty(Instance.Dependencies);
        Assert.DoesNotContain(audit.Logs, log => log.Action == AuditAction.DiscoveryLinkAutoAccepted);
        if (change == "timeout")
        {
            Assert.Equal(0, Row.Consecutive);
            Assert.Contains("verification", Row.RuleNote);
        }
        if (change == "dismissed") Assert.Equal(DiscoveryDecision.Dismissed, Row.Decision);
        if (change == "removed") Assert.Empty(store.Current!.DiscoverySchedules);
    }

    [Fact]
    public async Task ConcurrentScanIsRejectedAndPausingDiscardsTheInFlightResult()
    {
        await Seed();
        await Save(2);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ClientActivity>(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.Setup(a => a.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()))
            .Returns(() => { started.TrySetResult(); return finish.Task; });
        var first = service.RunDueAsync(Plan.Id, Plan.Revision, default);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(Plan.Running(clock.Now));
        Assert.Equal(ErrorType.Conflict, (await service.RunNowAsync(Plan.Id, Plan.Revision, Allow, default)).ErrorType);
        var edit = Settings(2) with { Paused = true };
        Assert.True((await service.SaveAsync(edit, Allow, default)).IsSuccess);
        finish.SetResult(new("visible", signals));
        Assert.False((await first).IsSuccess);
        Assert.Null(Plan.NextRun);
        Assert.False(Plan.Due(clock.Now.AddDays(1)));
        Assert.Empty(Plan.Findings);
        Assert.False((await service.SaveAsync(edit, Allow, default)).IsSuccess);
        Assert.False((await service.RemoveAsync(Plan.Id, edit.ExpectedRevision!.Value, Allow, default)).IsSuccess);
    }

    private Task DisableUser() => store.UpdateAsync(s => s with {
        SecurityContext = s.SecurityContext with { Users = [s.SecurityContext.Users[0] with { IsDisabled = true }] }
    });

    [Theory]
    [InlineData("disabled")]
    [InlineData("endpoint")]
    [InlineData("vhost")]
    [InlineData("record changed")]
    [InlineData("environment")]
    [InlineData("deleted")]
    public async Task ScopeOrPermissionChangesSuspendBeforeAnyProviderRead(string kind)
    {
        await Seed();
        await Save(2);
        var s = store.Current!;
        var broker = s.MessageBrokers[0];
        var mq = s.RabbitMqIntegrations[0];
        switch (kind)
        {
            case "disabled": await DisableUser(); break;
            case "endpoint": await store.SaveAsync(s with { RabbitMqIntegrations = [mq with { Endpoint = new("https://other.test") }] }); break;
            case "vhost": await store.SaveAsync(s with { RabbitMqIntegrations = [mq with { VirtualHost = "west" }] }); break;
            case "environment": await store.SaveAsync(s with { MessageBrokers = [broker with { EnvironmentId = Guid.NewGuid() }] }); break;
            case "record changed": await store.SaveAsync(s with { MessageBrokers = [broker with { Queues = [] }] }); break;
            case "deleted": await store.SaveAsync(s with { RabbitMqIntegrations = [] }); break;
        }
        rabbit.Invocations.Clear();
        Assert.False((await service.RunDueAsync(Plan.Id, Plan.Revision, default)).IsSuccess);
        Assert.NotNull(Plan.Suspension);
        Assert.Null(Plan.NextRun);
        Assert.False(Plan.Due(clock.Now.AddDays(30)));
        Assert.Empty(rabbit.Invocations);
        Assert.Empty(Instance.Dependencies);
    }

    [Fact]
    public async Task DefaultsAreOffAndManualRepetitionNeverAllowsAnUnselectedItem()
    {
        await Seed();
        Assert.Empty(store.Current!.DiscoverySchedules);
        await Save();
        await Scan();
        await Scan();
        await Scan();
        Assert.Equal(0, Row.Consecutive);
        Assert.Empty(Instance.Dependencies);
        Assert.False((await service.SaveAsync(Settings(1), Allow, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(6), Allow, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(2, 0), Allow, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(2, 14), Allow, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(2, 10081), Allow, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(2) with { TrustedIds = [Guid.NewGuid()] }, Allow, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(2), (_, k) => k != ApplicationPermissions.UpdateInstanceKey, default)).IsSuccess);
        Assert.False((await service.SaveAsync(Settings(2) with { TrustedIds = [] }, Allow, default)).IsSuccess);
        Assert.Empty(Instance.Dependencies);
    }

    [Fact]
    public async Task ServiceBusSchedulesRequireInventoryReviewAndKeepTheSameFindingAcrossEquivalentPaths()
    {
        await Seed("servicebus", existing: false);
        var now = clock.Now.UtcDateTime;
        var ns = new ServiceBusConnection(connection, "Orders namespace", target,
            $"/subscriptions/{Guid.NewGuid()}/resourceGroups/lab/providers/Microsoft.ServiceBus/namespaces/orders",
            SecretProviderAuthMode.ManagedIdentity, now, now);
        await store.UpdateAsync(s => s with {
            ServiceBusIntegrations = [ns], MessageBrokers = [s.MessageBrokers.Single() with { Kind = "Azure Service Bus" }]
        });
        var name = "Orders/Payments";
        serviceBus.Setup(x => x.DiscoverAsync(connection, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Result<ServiceBusDiscoveryResponse>.Success(new(ns.NamespaceResourceId, clock.Now, "visible",
                [new(name, "Active", new("unknown", []))], new("unknown", []), [])));
        Assert.False((await service.SaveAsync(Settings(), Allow, default)).IsSuccess);
        await Save(include: true);
        await Scan();
        var first = Row;
        Assert.Equal(DiscoveryDecision.Pending, first.Decision);
        Assert.Null(first.Link);
        Assert.Empty(Instance.Dependencies);
        var selection = new ImportSelection(provider, connection, first.Candidate.Item,
            FindingId: first.Id, FindingRevision: first.Revision);
        var preview = (await imports.PreviewAsync(selection, default)).Value!;
        name = "orders~payments";
        await Scan();
        Assert.Equal(first.Id, Row.Id);
        Assert.NotEqual(first.Revision, Row.Revision);
        Assert.Equal(ErrorType.Conflict, (await imports.ApplyAsync(preview, default)).ErrorType);
        preview = (await imports.PreviewAsync(selection with { Item = Row.Candidate.Item, FindingRevision = Row.Revision }, default)).Value!;
        trusted = (await imports.ApplyAsync(preview, default)).Value!.InventoryId;
        Assert.False((await service.SaveAsync(Settings(2, include: true), Allow, default)).IsSuccess);
        await Scan();
        Assert.Equal(first.Id, Row.Id);
        Assert.Equal(DiscoveryDecision.Accepted, Row.Decision);
        Assert.Equal(trusted, Assert.Single(store.Current!.MessageBrokers.Single().Queues!).Id);
        Assert.Equal(0, activityReads);
        Assert.Empty(Instance.Dependencies);
    }

    [Fact]
    public async Task OnlyVisibleFindingsAreReturnedIncludingMixedBrokerScans()
    {
        await Seed(existing: false);
        await Save(include: true);
        await Scan();
        Assert.Equal(2, Plan.Findings.Count);
        var s = store.Current!;
        Assert.Empty(service.Board(s, owner, k => k != IntegrationReviewPermissions.ImportKey));
        Assert.Empty(service.Board(s, owner, k => k != "rabbitmqintegrations:read"));
        var broker = Assert.Single(service.Board(s, owner, k => k != "accounts:read"));
        Assert.Equal("queue", Assert.Single(broker.Findings).Candidate.Item.Kind);
        var accounts = Assert.Single(service.Board(s, owner, k => k != ApplicationPermissions.ReadKey));
        Assert.Equal("account", Assert.Single(accounts.Findings).Candidate.Item.Kind);
        Assert.Null(accounts.Schedule!.LastRun!.ActivityCoverage);
        Assert.False(accounts.CanConfigure);
        Assert.False(Assert.Single(service.Board(s, null, _ => true)).CanConfigure);
        var finding = accounts.Findings[0];
        Assert.False((await service.DecideAsync(finding.Id, new(finding.Revision, true), (_, k) => k != "accounts:read", default)).IsSuccess);
        var item = new ImportSelection(provider, connection, finding.Candidate.Item, FindingId: finding.Id, FindingRevision: finding.Revision);
        var preview = (await imports.PreviewAsync(item, default)).Value!;
        Assert.True((await imports.ApplyAsync(preview, default)).IsSuccess);
        Assert.Equal(DiscoveryDecision.Accepted, Plan.Findings.Single(f => f.Id == finding.Id).Decision);
        Assert.Single(store.Current!.Accounts);
    }

    [Fact]
    public async Task DeletedDependencyIsHeldForHumanReviewEvenAfterRepeatedActivity()
    {
        await Seed();
        await Save(2);
        await Scan();
        await Scan();
        Assert.Single(Instance.Dependencies);
        await store.UpdateAsync(s => s with {
            Applications = [s.Applications[0] with { Instances = [Instance with { Dependencies = [] }] }]
        });
        await Scan();
        await Scan();
        Assert.Empty(Instance.Dependencies);
        Assert.True(Row.ManualOnly);
        Assert.Equal(DiscoveryDecision.Pending, Row.Decision);
    }

    [Fact]
    public async Task QueueAndRulesSurviveAStoreRestartWithoutRawClientLabels()
    {
        await Seed();
        await Save(3);
        await Scan();
        var path = Directory.CreateTempSubdirectory();
        try
        {
            var options = new JsonFuseStoreOptions { DataDirectory = path.FullName };
            using (var json = new JsonFuseStore(options)) await json.SaveAsync(store.Current!);
            using var reopened = new JsonFuseStore(options);
            var plan = Assert.Single((await reopened.GetAsync()).DiscoverySchedules);
            Assert.Equal(Plan.Revision, plan.Revision);
            Assert.Equal(Plan.NextRun, plan.NextRun);
            Assert.Equal(Row.Id, Assert.Single(plan.Findings).Id);
            Assert.Equal(1, plan.Findings[0].Consecutive);
            Assert.Equal(trusted, Assert.Single(plan.Trusted).Id);
            var saved = await File.ReadAllTextAsync(Path.Combine(path.FullName, "discoveryschedules.json"));
            Assert.DoesNotContain("Order_Worker", saved);
            Assert.DoesNotContain("broker.test", saved);
            Assert.DoesNotContain("exclusive", saved, StringComparison.OrdinalIgnoreCase);
        }
        finally { path.Delete(recursive: true); }
    }

    [Fact]
    public async Task ConfirmationInConnectionsClosesTheExactQueueEntryAndPreservesTheEvidenceLink()
    {
        await Seed();
        await Save(2);
        await Scan();
        var rowId = Row.Id;
        var fromConnections = Proposal() with { FindingId = null, FindingRevision = null };
        var preview = (await imports.PreviewAsync(fromConnections, default)).Value!;
        Assert.True((await imports.ApplyAsync(preview, default)).Value!.Linked);
        Assert.Equal(DiscoveryDecision.Accepted, Row.Decision);
        Assert.Equal(rowId, Row.Id);
        Assert.Equal(Assert.Single(Instance.Dependencies).Id, Row.DependencyId);
        Assert.Contains(rowId.ToString(), audit.Logs[^1].ChangeDetails);
        await Scan();
        Assert.Equal(DiscoveryDecision.Accepted, Row.Decision);
        Assert.Single(Instance.Dependencies);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissedIntervalsAndAbandonedScansCannotBuildAgreement(bool interrupted)
    {
        await Seed();
        await Save(2);
        await Scan();
        if (interrupted)
        {
            var abandoned = Plan with { RunId = Guid.NewGuid(), LeaseUntil = clock.Now.AddMinutes(4) };
            await store.UpdateAsync(s => s with { DiscoverySchedules = [abandoned] });
        }
        else clock.Now = clock.Now.AddHours(4);
        await Scan();
        Assert.Equal(1, Row.Consecutive);
        Assert.Empty(Instance.Dependencies);
        await Scan();
        Assert.Equal(DiscoveryDecision.AutoAccepted, Row.Decision);
    }

    [Fact]
    public async Task ReviewCompletedWhileScanIsInFlightRetainsTheDecisionAndExactEvidence()
    {
        await Seed();
        await Save(2);
        await Scan();
        var preview = (await imports.PreviewAsync(Proposal(), default)).Value!;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = new TaskCompletionSource<ClientActivity>(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.SetupSequence(a => a.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()))
            .Returns(() => { started.TrySetResult(); return reply.Task; })
            .ReturnsAsync(new ClientActivity("visible", signals));
        var scan = Scan();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True((await imports.ApplyAsync(preview, default)).IsSuccess);
        var reviewed = Row;
        reply.SetResult(new("unavailable", []));
        await scan;
        Assert.Equal(reviewed, Row);
        Assert.Equal(DiscoveryDecision.Accepted, Row.Decision);
        Assert.Single(Instance.Dependencies);
    }

    [Fact]
    public async Task RotatingCredentialsRetainsDecisionsButChangingTheDestinationStartsFresh()
    {
        await Seed();
        await Save();
        await Scan();
        var preview = (await imports.PreviewAsync(Proposal(), default)).Value!;
        Assert.True((await imports.ApplyAsync(preview, default)).Value!.Linked);
        var accepted = Row.Id;
        var original = store.Current!.RabbitMqIntegrations[0];
        var rotated = original with { UpdatedAt = original.UpdatedAt.AddHours(1) };
        await store.UpdateAsync(s => s with { RabbitMqIntegrations = [rotated] });
        Assert.NotNull(service.Board(store.Current!, owner, _ => true).Single().Schedule!.Suspension);
        await Save();
        Assert.Equal(accepted, Row.Id);
        Assert.Equal(DiscoveryDecision.Accepted, Row.Decision);
        Assert.Null(Plan.LastRun);
        await store.UpdateAsync(s => s with { RabbitMqIntegrations = [rotated with { VirtualHost = "west" }] });
        await Save();
        Assert.Empty(Plan.Findings);
        Assert.Single(Instance.Dependencies);
    }

    [Fact]
    public async Task SchedulingRequiresDurableRolePermissionsEvenOnAnUnrestrictedSite()
    {
        await Seed();
        var role = Guid.NewGuid();
        var person = store.Current!.SecurityContext.Users[0] with { IsAdmin = false, RoleIds = [role] };
        var keys = new[] { IntegrationReviewPermissions.ManageKey, IntegrationReviewPermissions.ReadKey,
            IntegrationReviewPermissions.RefreshKey, IntegrationReviewPermissions.ImportKey, ApplicationPermissions.ReadKey,
            ApplicationPermissions.UpdateInstanceKey, "rabbitmqintegrations:read", "messagebrokers:read" };
        Task Grant(params string[] permissions) => store.UpdateAsync(s => s with {
            SecurityContext = s.SecurityContext with {
                Users = [person], Roles = [new(role, "reviewer", "", permissions, DateTime.UtcNow, DateTime.UtcNow)],
                Posture = SecurityPosture.Unrestricted
            }
        });
        await Grant();
        Assert.Equal(ErrorType.Unauthorized, (await service.SaveAsync(Settings(), Allow, default)).ErrorType);
        await Grant(keys);
        await Save(2);
        await Scan();
        Assert.Equal(1, Row.Consecutive);
        await Grant(keys.Except([ApplicationPermissions.UpdateInstanceKey]).ToArray());
        var card = Assert.Single(service.Board(store.Current!, owner, _ => true));
        Assert.True(card.CanConfigure);
        Assert.False(card.CanAutomate);
        Assert.Empty(card.Schedule!.TrustedIds);
        Assert.NotNull(card.Schedule.Suspension);
        clock.Now = Plan.NextRun!.Value;
        Assert.False((await service.RunDueAsync(Plan.Id, Plan.Revision, default)).IsSuccess);
        Assert.Empty(Instance.Dependencies);
    }
}
