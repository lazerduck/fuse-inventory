using System.Text.Json;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Models;
using Fuse.Tests.TestInfrastructure;
using Xunit;

namespace Fuse.Tests.Services;

public sealed class ApplicationLinkTests
{
    private readonly Guid env = Guid.NewGuid(), instance = Guid.NewGuid(), target = Guid.NewGuid(), login = Guid.NewGuid();
    private readonly Snapshot inventory;
    private readonly ReviewSource database;
    private readonly DiscoveryCandidate role;

    public ApplicationLinkTests()
    {
        inventory = new InMemoryFuseStore().Current! with {
            Applications = [new(Guid.NewGuid(), "Invoice processor", null, null, null, null, null, null, null, [],
                [new(instance, env, null, null, null, null, null, [], [], default, default)], [], default, default)],
            DataStores = [new(target, "Orders", null, "PostgreSQL", env, null, null, [], default, default)]
        };
        database = new("postgresql", Guid.NewGuid(), "Orders connection", target, default);
        role = new(new("account", "reader", "cluster"), DiscoveryMatch.Linked, login);
    }

    private ApplicationLinkReport Run(Snapshot s, params ClientSignal[] signals) =>
        ApplicationLinks.Resolve(s, database, [role], new("visible", signals));

    [Fact]
    public void PoolSessionsAreGroupedAndUnrecognisedValuesAreNeverReturned()
    {
        var report = Run(inventory, new("reader", "invoice-processor"), new("reader", "INVOICE_processor"),
            new("Reader", "invoice-processor"), new("reader", "Invoice processor v2"), new("reader", "private-value"),
            new("reader", "invoiceprocessor"), new("reader", ""));
        Assert.Equal(4, report.Unmatched); // The unseen "Reader" role is excluded entirely.
        var match = Assert.Single(report.Matches);
        Assert.Equal(2, match.Observations);
        Assert.Equal(instance, match.InstanceId);
        Assert.Equal(LinkDisposition.Suggested, match.Disposition);
        Assert.DoesNotContain("private-value", JsonSerializer.Serialize(report));
        Assert.DoesNotContain("invoice-processor", JsonSerializer.Serialize(report));
    }

    [Fact]
    public void ResolveOnlyOneInstanceInTheTargetEnvironmentAndExcludeDuplicateInstanceIds()
    {
        var app = inventory.Applications[0];
        var node = app.Instances[0];
        var other = node with { Id = Guid.NewGuid(), EnvironmentId = Guid.NewGuid() };
        var signal = new ClientSignal("reader", "Invoice processor");
        Snapshot Also(ApplicationInstance extra) => inventory with {
            Applications = [app, app with { Id = Guid.NewGuid(), Name = "invoice-processor", Instances = [extra] }]
        };
        Assert.Equal(instance, Assert.Single(Run(Also(other), signal).Matches).InstanceId);
        Assert.Equal(1, Run(Also(other with { EnvironmentId = env }), signal).Ambiguous);
        Assert.Equal(1, Run(Also(other with { Id = instance }), signal).Ambiguous);
        Assert.Empty(Run(inventory with { Applications = [app with { Instances = [other] }] }, signal).Matches);
        Assert.Empty(Run(inventory with { DataStores = [] }, signal).Matches);
    }

    [Fact]
    public void TheExactLoginAndDestinationDetermineWhetherAConnectionIsDocumented()
    {
        var app = inventory.Applications[0];
        var dep = new ApplicationInstanceDependency(Guid.NewGuid(), target, TargetKind.DataStore, null, DependencyAuthKind.Account, login, null);
        LinkDisposition State(ApplicationInstanceDependency d)
        {
            var data = inventory with { Applications = [app with {
                Instances = [app.Instances[0] with { Dependencies = [d] }] }] };
            return Assert.Single(Run(data, new ClientSignal("reader", "Invoice Processor")).Matches).Disposition;
        }
        Assert.Equal(LinkDisposition.Documented, State(dep));
        Assert.Equal(LinkDisposition.CheckExisting, State(dep with { AccountId = Guid.NewGuid() }));
        Assert.Equal(LinkDisposition.CheckExisting, State(dep with { AuthKind = DependencyAuthKind.None }));
        Assert.Equal(LinkDisposition.Suggested, State(dep with { TargetKind = TargetKind.MessageBroker }));
        Assert.Equal(LinkDisposition.Suggested, State(dep with { TargetId = Guid.NewGuid() }));
    }

    [Fact]
    public void RealmClientsHaveNoEnvironmentAndCannotOverrideAnOwner()
    {
        var source = new ReviewSource("keycloak", Guid.NewGuid(), "Sign-in", null, default);
        var client = new DiscoveryCandidate(new("client", "invoice-processor", "realm"), DiscoveryMatch.SelectOwner);
        ApplicationLinkReport Match(Snapshot s, DiscoveryCandidate c) =>
            ApplicationLinks.Resolve(s, source, [c], new("visible", [new(c.Item.Name, c.Item.Name)]));
        Assert.Equal(LinkDisposition.Suggested, Assert.Single(Match(inventory, client).Matches).Disposition);
        Assert.Equal(LinkDisposition.CheckExisting, Assert.Single(Match(inventory, client with { OwnerInstanceId = Guid.NewGuid() }).Matches).Disposition);
        Assert.Equal(LinkDisposition.Documented, Assert.Single(Match(inventory, client with { OwnerInstanceId = instance }).Matches).Disposition);
        var app = inventory.Applications[0];
        var other = app.Instances[0] with { EnvironmentId = Guid.NewGuid(), Id = Guid.NewGuid() };
        Assert.Equal(1, Match(inventory with { Applications = [app with { Instances = [..app.Instances, other] }] }, client).Ambiguous);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("unavailable")]
    [InlineData("future-status")]
    public void UnusableActivityCannotSuggestLinksEvenWithResidualData(string status)
    {
        var report = ApplicationLinks.Resolve(inventory, database, [role], new(status, [new("reader", "Invoice processor")]));
        Assert.Empty(report.Matches);
        Assert.Equal(0, report.Unmatched);
        Assert.Equal(0, report.Ambiguous);
    }

    [Fact]
    public void UnknownConsumerStatePreventsAutomaticMatchesWhileKeepingVisibleEvidence()
    {
        var queue = new { vhost = "east", name = "orders" };
        var channel_details = new { connection_name = "c" };
        var known = new { active = true, queue, channel_details };
        var connections = JsonSerializer.SerializeToElement(new[] {
            new { name = "c", vhost = "east", client_properties = new { connection_name = "worker" } }
        });
        foreach (var unknown in new object[] { new { queue, channel_details }, new { active = "unknown", queue, channel_details } })
        {
            var result = ClientActivityReader.MatchConsumers("east",
                JsonSerializer.SerializeToElement(new object[] { known, unknown }), connections);
            Assert.Equal("limited", result.Coverage);
            Assert.Equal(new ClientSignal("orders", "worker"), Assert.Single(result.Signals));
        }
        var explicitStandby = new { active = false, queue, channel_details };
        var complete = ClientActivityReader.MatchConsumers("east",
            JsonSerializer.SerializeToElement(new[] { known, explicitStandby }), connections);
        Assert.Equal("visible", complete.Coverage);
        Assert.Single(complete.Signals);
    }

    [Fact]
    public void ConsumersJoinOnlyThroughTheConfiguredVirtualHostAndActiveChannel()
    {
        var consumers = JsonSerializer.SerializeToElement(new[] {
            new { active = true, queue = new { vhost = "east", name = "orders" }, channel_details = new { connection_name = "c" } },
            new { active = false, queue = new { vhost = "east", name = "passive" }, channel_details = new { connection_name = "c" } },
            new { active = true, queue = new { vhost = "west", name = "other" }, channel_details = new { connection_name = "c" } }
        });
        var row = new { name = "c", vhost = "east", client_properties = new { connection_name = "worker" } };
        var batch = ClientActivityReader.MatchConsumers("east", consumers, JsonSerializer.SerializeToElement(new[] { row }));
        Assert.Equal("limited", batch.Coverage);
        Assert.Equal(new ClientSignal("orders", "worker"), Assert.Single(batch.Signals));
        foreach (var connections in new[] { new[] { row with { vhost = "west" } }, new[] { row, row }, new[] { row with { name = "different" } } })
        {
            var result = ClientActivityReader.MatchConsumers("east", consumers, JsonSerializer.SerializeToElement(connections));
            Assert.Empty(Assert.Single(result.Signals).Client);
        }
    }
}
