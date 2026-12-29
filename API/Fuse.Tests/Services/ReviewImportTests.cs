using System.Security.Claims;
using Fuse.API.Controllers;
using Fuse.API.CurrentUser;
using Fuse.API.Middleware;
using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Areas.KeycloakIntegration;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.MongoDbIntegration;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.RedisIntegration;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Fuse.Core.Responses;
using Fuse.Tests.TestInfrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Fuse.Tests.Services;

public class ReviewImportTests
{
    private readonly InMemoryFuseStore store = new();
    private readonly Mock<IRabbitMqIntegrationService> rabbit = new();
    private readonly Mock<IMongoDbIntegrationService> mongo = new();
    private readonly Mock<IKeycloakIntegrationService> kc = new();
    private readonly Mock<IServiceBusIntegrationService> bus = new();
    private readonly Mock<IClientActivityReader> activity = new();
    private readonly FakeAuditService audit = new();
    private readonly ReviewImportService service;
    private readonly DateTime now = DateTime.UtcNow;
    private readonly Guid brokerId = Guid.NewGuid(), integration = Guid.NewGuid(), instance = Guid.NewGuid(), env = Guid.NewGuid();
    private readonly string[] read = [IntegrationReviewPermissions.ImportKey, IntegrationReviewPermissions.ReadKey,
        RabbitMqIntegrationPermissions.ReadKey, MessageBrokerPermissions.ReadKey, ApplicationPermissions.ReadKey];
    private readonly Guid roleId = Guid.NewGuid();
    private string vhost = "east", coverage = "complete";
    private bool hasQueue = true;

    public ReviewImportTests()
    {
        service = new(store, audit, Mock.Of<ICurrentUser>(), Mock.Of<IPostgreSqlIntegrationService>(), Mock.Of<IRedisIntegrationService>(),
            mongo.Object, rabbit.Object, kc.Object, bus.Object, activity.Object);
        rabbit.Setup(r => r.DiscoverAsync(integration, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Result<RabbitMqDiscoveryResponse>.Success(new(integration, now, vhost, "connected", coverage, "complete", "denied",
                hasQueue ? [new("orders", "queues", vhost, "classic")] : [], [], ["publisher"], [], [], [])));
    }
    [Fact]
    public async Task SuggestedConsumerIsBoundToItsDirectionAndRecheckedAtConfirmation()
    {
        await Seed();
        var signals = new ClientActivity("visible", [new("orders", "worker")]);
        activity.Setup(x => x.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => signals);
        var source = ReviewSources.All(store.Current!).Single();
        async Task<ApplicationLink> Link() => Assert.Single((await service.CompareAsync(source, (_, _) => true,
            default, canReadApps: _ => true)).Value!.ApplicationLinks!.Matches);
        var hint = await Link();
        Assert.Equal(LinkDisposition.Suggested, hint.Disposition);
        Assert.Equal(instance, hint.InstanceId);
        var suggested = Queue() with { RequireEvidence = true, Interaction = DependencyInteraction.Consumes };
        Assert.False((await service.PreviewAsync(suggested with { Interaction = DependencyInteraction.Publishes }, default)).IsSuccess);
        var preview = (await service.PreviewAsync(suggested, default)).Value!;
        signals = new("visible", []);
        Assert.Equal(ErrorType.Conflict, (await service.ApplyAsync(preview, default)).ErrorType);
        Assert.Empty(store.Current!.Applications[0].Instances[0].Dependencies);
        Assert.Empty(store.Current.MessageBrokers[0].Queues ?? []);
        signals = new("visible", [new("orders", "worker")]);
        Assert.True((await service.ApplyAsync(preview, default)).Value!.Linked);
        Assert.False((await service.ApplyAsync(preview, default)).Value!.Linked);
        var saved = Assert.Single(store.Current!.Applications[0].Instances[0].Dependencies);
        Assert.NotNull(saved.DiscoveryConfirmedAt);
        Assert.Equal(DependencyInteraction.Consumes, saved.Interaction);
        Assert.Equal(LinkDisposition.Documented, (await Link()).Disposition);
    }

    [Fact]
    public async Task ActivityIsNotRequestedForUnreadableTargetsOrWhenOnlyBrokerUsersAreVisible()
    {
        await Seed();
        var source = ReviewSources.All(store.Current!).Single();
        foreach (var allowApps in new[] { true, false })
        {
            var report = (await service.CompareAsync(source, (_, row) => row.Item.Kind == "account",
                default, _ => allowApps)).Value!;
            Assert.Null(report.ApplicationLinks);
        }
        activity.Verify(x => x.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task LinkInspectionRequiresApplicationVisibilityBeforeAndAfterTheRead()
    {
        await Seed();
        await Grant();
        var controller = Controller();
        async Task Revoke() => await store.UpdateAsync(s => s with {
            SecurityContext = s.SecurityContext with {
                Roles = [new(roleId, "tester", "", [..read.Where(k => k != ApplicationPermissions.ReadKey)], now, now)]
            }
        });
        activity.Setup(x => x.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { await Revoke(); return new ClientActivity("visible", [new("orders", "worker")]); });
        for (var i = 0; i < 2; i++)
        {
            var result = await controller.Compare("rabbitmq", integration, default);
            var report = Assert.IsType<DiscoveryReport>(Assert.IsType<OkObjectResult>(result.Result).Value);
            Assert.Null(report.ApplicationLinks);
            Assert.Equal("queue", Assert.Single(report.Candidates).Item.Kind);
        }
        activity.Verify(x => x.ReadAsync(It.IsAny<Snapshot>(), It.IsAny<ReviewSource>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private async Task Seed()
    {
        var broker = new MessageBroker(brokerId, "primary", null, "RabbitMQ", env, null, [], now, now);
        var conn = new RabbitMqIntegration(integration, "broker", brokerId, vhost, new("https://broker.test"), "inspector", null, now, now);
        var app = new Application(Guid.NewGuid(), "worker", null, null, null, null, null, null, null, [],
            [new(instance, env, null, null, null, null, null, [], [], now, now)], [], now, now);
        await store.UpdateAsync(s => s with { Applications = [app], RabbitMqIntegrations = [conn], MessageBrokers = [broker] });
    }
    private async Task Grant(params string[] writes) => await store.UpdateAsync(s => s with {
        SecurityContext = s.SecurityContext with { Posture = SecurityPosture.FullyRestricted,
            Roles = [new(roleId, "tester", "", [..read, ..writes], now, now)] }
    });
    private ReviewImportsController Controller()
    {
        var controller = new ReviewImportsController(service, store, new RequestPermissions([
            new IntegrationReviewPermissions(), new RabbitMqIntegrationPermissions(), new MessageBrokerPermissions(),
            new AccountPermissions(), new ApplicationPermissions(), new DataStorePermissions()]), new EphemeralDataProtectionProvider());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(AuthenticationMiddleware.RoleIdClaimType,
                roleId.ToString())], "session")) } };
        return controller;
    }
    private ImportSelection Queue() => new("rabbitmq", integration, new("queue", "orders", vhost), instance);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryRechecksAccountAccessAfterWaitingForTheProvider(bool compare)
    {
        await Seed();
        await Grant(AccountPermissions.ReadKey);
        var controller = Controller();
        rabbit.Setup(r => r.DiscoverAsync(integration, It.IsAny<CancellationToken>())).Returns(async () =>
        {
            await Grant();
            return Result<RabbitMqDiscoveryResponse>.Success(new(integration, now, vhost, "connected", coverage, "complete", "denied",
                [new("orders", "queues", vhost, "classic")], [], ["publisher"], [], [], []));
        });
        if (compare)
        {
            var report = Assert.IsType<DiscoveryReport>(
                Assert.IsType<OkObjectResult>((await controller.Compare("rabbitmq", integration, default)).Result).Value);
            Assert.Equal("queue", Assert.Single(report.Candidates).Item.Kind);
        }
        else
        {
            var rows = Assert.IsAssignableFrom<IEnumerable<ObservedItem>>(
                Assert.IsType<OkObjectResult>((await controller.Choices("rabbitmq", integration, default)).Result).Value);
            Assert.Equal("queue", Assert.Single(rows).Kind);
        }
    }

    [Fact]
    public async Task RejectsAnAmbiguousInstanceIdEvenIfItChangedAfterPreview()
    {
        await Seed();
        var plan = (await service.PreviewAsync(Queue(), default)).Value!;
        await store.UpdateAsync(s => s with { Applications = [..s.Applications, s.Applications.Single() with { Id = Guid.NewGuid() }] });
        Assert.Equal(ErrorType.Conflict, (await service.PreviewAsync(Queue(), default)).ErrorType);
        Assert.Equal(ErrorType.Conflict, (await service.ApplyAsync(plan, default)).ErrorType);
        Assert.Null(store.Current!.MessageBrokers.Single().Queues);
    }

    [Fact]
    public async Task ComparisonFiltersAccountsAndClassifiesExistingNewAndUnobservedWithoutWriting()
    {
        await Seed();
        var controller = Controller();
        await Grant();
        async Task<DiscoveryReport> Compare() => Assert.IsType<DiscoveryReport>(
            Assert.IsType<OkObjectResult>((await controller.Compare("rabbitmq", integration, default)).Result).Value);
        var before = store.Current;
        var first = await Compare();
        Assert.Equal(DiscoveryMatch.New, Assert.Single(first.Candidates).Match);
        Assert.Same(before, store.Current);
        var id = Guid.NewGuid();
        await store.UpdateAsync(s => s with { MessageBrokers = [s.MessageBrokers.Single() with {
            Queues = [new(id, "orders", null)] }] });
        var documented = Assert.Single((await Compare()).Candidates);
        Assert.Equal(id, documented.InventoryId);
        Assert.Equal(DiscoveryMatch.Documented, documented.Match);
        var preview = (await service.PreviewAsync(Queue(), default)).Value!;
        Assert.True((await service.ApplyAsync(preview, default)).IsSuccess);
        Assert.Equal(DiscoveryMatch.Linked, Assert.Single((await Compare()).Candidates).Match);
        await Grant(AccountPermissions.ReadKey);
        var both = await Compare();
        Assert.Equal(2, both.Candidates.Count);
        hasQueue = false;
        coverage = "partial";
        var missing = await Compare();
        Assert.Equal("limited", missing.Coverage);
        Assert.DoesNotContain(missing.Candidates, x => x.Match == DiscoveryMatch.Unobserved);
        coverage = "complete";
        Assert.Equal(id, Assert.Single((await Compare()).Candidates, x => x.Match == DiscoveryMatch.Unobserved).InventoryId);
        rabbit.Setup(r => r.DiscoverAsync(integration, It.IsAny<CancellationToken>())).ReturnsAsync(
            Result<RabbitMqDiscoveryResponse>.Failure("internal connection error"));
        var failed = await Compare();
        Assert.Empty(failed.Candidates);
        Assert.Equal("unavailable", failed.Coverage);
        Assert.Equal(id, Assert.Single(store.Current!.MessageBrokers.Single().Queues!).Id);
        Assert.Single(audit.Logs);
    }

    [Fact]
    public async Task ComparisonDetectsAnIncompatibleVhostAndRequiresImportPermission()
    {
        await Seed();
        var controller = Controller();
        await Grant();
        var preview = (await service.PreviewAsync(Queue(), default)).Value!;
        Assert.True((await service.ApplyAsync(preview, default)).IsSuccess);
        vhost = "west";
        await store.UpdateAsync(s => s with { RabbitMqIntegrations = [s.RabbitMqIntegrations.Single() with { VirtualHost = vhost }] });
        var result = (await controller.Compare("rabbitmq", integration, default)).Result;
        var report = Assert.IsType<DiscoveryReport>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(DiscoveryMatch.Conflict, Assert.Single(report.Candidates).Match);
        await store.UpdateAsync(s => s with { SecurityContext = s.SecurityContext with { Roles = [] } });
        Assert.Equal(403, Assert.IsType<StatusCodeResult>((await controller.Compare("rabbitmq", integration, default)).Result).StatusCode);
    }

    [Fact]
    public async Task QueueLinksAreScopedToTheChannelAndDirectionAndCanBeReplayed()
    {
        await Seed();
        foreach (var direction in new[] { DependencyInteraction.Publishes, DependencyInteraction.Consumes })
        {
            var preview = (await service.PreviewAsync(Queue() with { Interaction = direction }, default)).Value!;
            Assert.True(preview.LinkDependency);
            Assert.True((await service.ApplyAsync(preview, default)).Value!.Linked);
            Assert.False((await service.ApplyAsync(preview, default)).Value!.Linked);
        }
        var snapshot = await store.GetAsync();
        var channel = Assert.Single(snapshot.MessageBrokers.Single().Queues!);
        var links = snapshot.Applications.Single().Instances.Single().Dependencies;
        Assert.Equal(2, links.Count);
        Assert.All(links, d => Assert.Equal(channel.Id, d.ChannelId));
        Assert.Equal(DependencyInteraction.Publishes, links[0].Interaction);
        Assert.Equal(DependencyInteraction.Consumes, links[1].Interaction);
        Assert.False((await service.PreviewAsync(Queue() with { Interaction = DependencyInteraction.Writes }, default)).IsSuccess);
    }

    [Fact]
    public async Task SignedQueueImportRechecksExactPermissionsAndPresenceAndCanBeReplayed()
    {
        await Seed();
        var controller = Controller();
        await Grant(MessageBrokerPermissions.UpdateKey, ApplicationPermissions.UpdateKey);
        Assert.Equal(403, Assert.IsType<StatusCodeResult>((await controller.Preview(Queue(), default)).Result).StatusCode);
        await Grant(MessageBrokerPermissions.UpdateKey, ApplicationPermissions.UpdateInstanceKey);
        coverage = "partial";
        var preview = Assert.IsType<ImportPreview>(Assert.IsType<OkObjectResult>((await controller.Preview(Queue(), default)).Result).Value);
        Assert.Equal("limited", preview.Selection.Item.Coverage);
        Assert.IsType<ConflictObjectResult>((await controller.Confirm(preview with { Destination = "wrong" }, default)).Result);
        await Grant(ApplicationPermissions.UpdateInstanceKey);
        Assert.Equal(403, Assert.IsType<StatusCodeResult>((await controller.Confirm(preview, default)).Result).StatusCode);
        await Grant(MessageBrokerPermissions.UpdateKey, ApplicationPermissions.UpdateInstanceKey);
        hasQueue = false;
        Assert.Equal(409, Assert.IsType<ObjectResult>((await controller.Confirm(preview, default)).Result).StatusCode);
        hasQueue = true;
        var jsonDate = DateTimeOffset.FromUnixTimeMilliseconds(new DateTimeOffset(preview.ConnectionVersion).ToUnixTimeMilliseconds()).UtcDateTime;
        var confirmed = (await controller.Confirm(preview with { ConnectionVersion = jsonDate }, default)).Result;
        var receipt = Assert.IsType<ImportReceipt>(Assert.IsType<OkObjectResult>(confirmed).Value);
        var again = Assert.IsType<ImportReceipt>(Assert.IsType<OkObjectResult>((await controller.Confirm(preview, default)).Result).Value);
        Assert.Equal(new ImportReceipt(receipt.InventoryId, false, false), again);
        var saved = await store.GetAsync();
        Assert.Equal("limited", Assert.Single(saved.MessageBrokers.Single().Queues!).ImportedFrom?.Coverage);
        Assert.Single(saved.Applications.Single().Instances.Single().Dependencies);
        Assert.Single(audit.Logs);
        vhost = "west";
        await store.UpdateAsync(s => s with { RabbitMqIntegrations = [s.RabbitMqIntegrations.Single() with { VirtualHost = vhost }] });
        Assert.Equal(ErrorType.Conflict, (await service.PreviewAsync(Queue(), default)).ErrorType);
    }

    [Fact]
    public async Task DenialDuringCommitAndInterveningManualRecordRequireFreshPreview()
    {
        await Seed();
        var preview = (await service.PreviewAsync(Queue(), default)).Value!;
        Assert.Equal(ErrorType.Unauthorized, (await service.ApplyAsync(preview, default, (_, _) => false)).ErrorType);
        await store.UpdateAsync(s => s with { MessageBrokers = [s.MessageBrokers.Single() with {
            Queues = [new(Guid.NewGuid(), "orders", "documented manually")] }] });
        Assert.Equal(ErrorType.Conflict, (await service.ApplyAsync(preview, default)).ErrorType);
        var adoption = (await service.PreviewAsync(Queue(), default)).Value!;
        Assert.True(adoption.RecordOrigin);
        Assert.True((await service.ApplyAsync(adoption, default)).IsSuccess);
        var adopted = Assert.Single((await store.GetAsync()).MessageBrokers.Single().Queues!);
        Assert.Equal("documented manually", adopted.Description);
        Assert.Equal(vhost, adopted.ImportedFrom!.Scope);
        Assert.NotNull(adopted.ImportedFrom.RecordedAt);
    }

    [Fact]
    public async Task ServiceBusReusesTheDocumentedPathAcrossDifferentCasingAndLimitedVisibility()
    {
        await Seed();
        var queueId = Guid.NewGuid();
        var connection = new ServiceBusConnection(integration, "namespace", brokerId,
            $"/subscriptions/{Guid.NewGuid()}/resourceGroups/test/providers/Microsoft.ServiceBus/namespaces/orders",
            SecretProviderAuthMode.ManagedIdentity, now, now);
        await store.UpdateAsync(s => s with {
            RabbitMqIntegrations = [], ServiceBusIntegrations = [connection],
            MessageBrokers = [s.MessageBrokers.Single() with {
                Kind = "Azure Service Bus", Queues = [new(queueId, "Orders/Payments", "Keep this description")] }]
        });
        var source = ReviewSources.All(store.Current!).Single();
        var name = "orders~payments";
        var visibility = "denied"; // A direct queue read can succeed even if listing the namespace fails.
        bus.Setup(x => x.DiscoverAsync(integration, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Result<ServiceBusDiscoveryResponse>.Success(new(connection.NamespaceResourceId, now, visibility,
                [new(name, "Active", new("unknown", []))], new("unknown", []), [])));
        async Task<DiscoveryCandidate> Scan() =>
            Assert.Single((await service.CompareAsync(source, (_, _) => true, default)).Value!.Candidates);
        var found = await Scan();
        Assert.Equal(DiscoveryMatch.Documented, found.Match);
        Assert.Equal("limited", found.Item.Coverage);
        var preview = (await service.PreviewAsync(new("servicebus", integration, found.Item,
            instance, DependencyInteraction.Publishes), default)).Value!;
        Assert.True(preview.RecordOrigin);
        Assert.True((await service.ApplyAsync(preview, default)).Value!.Linked);
        Assert.False((await service.ApplyAsync(preview, default)).Value!.Linked);
        visibility = "visible";
        name = "Orders/Payments";
        Assert.Equal(DiscoveryMatch.Linked, (await Scan()).Match);
        var saved = store.Current!;
        var channel = Assert.Single(saved.MessageBrokers.Single().Queues!);
        Assert.Equal("Keep this description", channel.Description);
        Assert.Equal(queueId, channel.Id);
        Assert.Equal(queueId, Assert.Single(saved.Applications.Single().Instances.Single().Dependencies).ChannelId);
        await store.UpdateAsync(s => s with { MessageBrokers = [s.MessageBrokers.Single() with {
            Queues = [channel, new(Guid.NewGuid(), "ORDERS~PAYMENTS", null)] }] });
        Assert.Equal(DiscoveryMatch.Conflict, (await Scan()).Match);
    }

    [Fact]
    public async Task SameMongoLoginInTwoAuthenticationDatabasesCreatesIndependentInventory()
    {
        var target = new DataStore(Guid.NewGuid(), "mongo", null, "MongoDB", env, null, null, [], now, now);
        var conn = new MongoDbIntegration(integration, "mongo", target.Id, new("mongodb://mongo.test/db"), "inspect", null, now, now, "admin", false);
        await store.UpdateAsync(s => s with { DataStores = [target], MongoDbIntegrations = [conn] });
        string[] sources = ["app", "admin"];
        mongo.Setup(x => x.DiscoverAsync(integration, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MongoDbDiscoveryResponse>.Success(
            new(integration, now, "db", "authenticated", "complete", [], "denied", [],
            sources.Select(x => new MongoDbUserScopeResponse(x, "complete")).ToArray(),
            sources.Select(x => new MongoDbUserResponse("same", x, [], [], [], "denied", [])).ToArray(), [], [])));
        foreach (var scope in sources)
        {
            var preview = (await service.PreviewAsync(new("mongodb", integration, new("account", "same", scope)), default)).Value!;
            Assert.True((await service.ApplyAsync(preview, default)).Value!.Created);
        }
        var accounts = (await store.GetAsync()).Accounts;
        Assert.Equal(sources.Order(), accounts.Select(a => a.ImportedFrom!.Scope).Order());
        Assert.All(accounts, a => Assert.Equal(a.Parameters!["authSource"], a.ImportedFrom!.Scope));
    }

    [Fact]
    public async Task AnAuthenticatedButDeniedClientListCannotSuggestAClientDisappeared()
    {
        await Seed();
        var connection = new KeycloakIntegration(integration, "realm", new("https://kc.test/realms/commerce"),
            "reader", "protected", now, now);
        await store.UpdateAsync(s => s with { KeycloakIntegrations = [connection] });
        var source = ReviewSources.All(store.Current!).Single(s => s.Provider == "keycloak");
        var status = "complete";
        bool visible = true;
        kc.Setup(k => k.DiscoverAsync(integration, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            Result<KeycloakDiscoveryResponse>.Success(new(connection.Issuer, now, "authenticated", status,
                visible ? [new("client-id", "web", true, false, null, "denied", [], [])] : [], [])));
        var plan = (await service.PreviewAsync(new("keycloak", integration,
            new("client", "web", connection.Issuer.AbsoluteUri), instance), default)).Value!;
        Assert.True((await service.ApplyAsync(plan, default)).Value!.Created);
        visible = false;
        foreach (var (providerStatus, expected) in new[] { ("denied", "denied"), ("timeout", "unavailable"),
            ("limited", "limited"), ("complete", "complete") })
        {
            status = providerStatus;
            var report = (await service.CompareAsync(source, (_, _) => true, default)).Value!;
            Assert.Equal(expected, report.Coverage);
            if (expected == "complete") Assert.Equal(DiscoveryMatch.Unobserved, Assert.Single(report.Candidates).Match);
            else Assert.Empty(report.Candidates);
            Assert.Single(store.Current!.Accounts);
        }
    }

    [Fact]
    public async Task SameKeycloakClientInTwoRealmsIsDistinctAndReplacementInvalidatesPreview()
    {
        await Seed();
        var nativeId = "alpha-client";
        var realms = new[] { "alpha", "beta" }.Select(name => new KeycloakIntegration(Guid.NewGuid(), name,
            new($"https://kc.test/realms/{name}"), "reader", "protected", now, now)).ToArray();
        await store.UpdateAsync(s => s with { KeycloakIntegrations = realms });
        foreach (var realm in realms)
            kc.Setup(k => k.DiscoverAsync(realm.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
                Result<KeycloakDiscoveryResponse>.Success(new(realm.Issuer, now, "connected", "limited",
                    [new(realm == realms[0] ? nativeId : "beta-client", "inventory", true, true, null, "denied", [], [])], [])));
        foreach (var realm in realms)
        {
            var preview = (await service.PreviewAsync(new("keycloak", realm.Id, new("client", "inventory", realm.Issuer.AbsoluteUri), instance), default)).Value!;
            if (realm == realms[0])
            {
                nativeId = "replacement";
                Assert.Equal(ErrorType.Conflict, (await service.ApplyAsync(preview, default)).ErrorType);
                nativeId = "alpha-client";
            }
            Assert.True((await service.ApplyAsync(preview, default)).Value!.Created);
        }
        var saved = (await store.GetAsync()).Accounts;
        Assert.Equal(2, saved.Select(a => a.ImportedFrom!.NativeId).Distinct().Count());
        Assert.All(saved, a => Assert.Null(a.UserName));
        var alpha = saved.Single(a => a.Parameters!["keycloakIssuer"] == realms[0].Issuer.AbsoluteUri);
        await store.UpdateAsync(s => s with { Accounts = s.Accounts.Select(a => a.Id != alpha.Id ? a : a with {
            Parameters = new(a.Parameters!) { ["keycloakIssuer"] = "https://KC.TEST/realms/alpha/" }
        }).ToArray() });
        var reused = await service.PreviewAsync(new("keycloak", realms[0].Id, new("client", "inventory", realms[0].Issuer.AbsoluteUri), instance), default);
        Assert.Equal(alpha.Id, reused.Value!.ExistingId);

        var source = ReviewSources.All(store.Current!).Single(x => x.Id == realms[0].Id);
        async Task<DiscoveryCandidate> Scan() =>
            Assert.Single((await service.CompareAsync(source, (_, _) => true, default)).Value!.Candidates);
        Assert.Equal(DiscoveryMatch.Linked, (await Scan()).Match);
        nativeId = "replaced";
        Assert.Equal(DiscoveryMatch.Conflict, (await Scan()).Match);
        nativeId = "alpha-client";
        await store.UpdateAsync(s => s with { Accounts = s.Accounts.Select(a => a.Id == alpha.Id
            ? a with { ImportedFrom = null } : a).ToArray() });
        var manual = await Scan();
        Assert.Equal(DiscoveryMatch.Documented, manual.Match);
        Assert.Equal(instance, manual.OwnerInstanceId);
        var another = Guid.NewGuid();
        await store.UpdateAsync(s => s with { Applications = [s.Applications.Single() with {
            Instances = [s.Applications.Single().Instances.Single(), s.Applications.Single().Instances.Single() with { Id = another }] }] });
        var wrong = await service.PreviewAsync(new("keycloak", source.Id, manual.Item, another), default);
        Assert.Equal(ErrorType.Conflict, wrong.ErrorType);
        await store.UpdateAsync(s => s with { Accounts = [] });
        Assert.Equal(DiscoveryMatch.SelectOwner, (await Scan()).Match);
    }
}
