using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Relationships;
using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Fuse.Core.Models;
using Fuse.Tests.TestInfrastructure;
using Xunit;

namespace Fuse.Tests.Services;

public class DependencyInteractionTests
{
    private readonly InMemoryFuseStore store;
    private readonly ApplicationService applications;
    private readonly MessageBrokerService brokers;
    private readonly Guid app = Guid.NewGuid(), instance = Guid.NewGuid(), env = Guid.NewGuid(), broker = Guid.NewGuid();
    private readonly Guid queue = Guid.NewGuid(), topic = Guid.NewGuid();

    public DependencyInteractionTests()
    {
        var now = DateTime.UtcNow;
        store = new(new InMemoryFuseStore().Current! with
        {
            Environments = [new(env, "Production", null, [])],
            Applications = [new(app, "Worker", null, null, null, null, null, null, null, [],
                [new(instance, env, null, null, null, null, null, [], [], now, now)], [], now, now)],
            MessageBrokers = [new(broker, "Orders", null, "RabbitMQ", env, null, [], now, now,
                [new(queue, "inbox", null)], [new(topic, "events", null, ["billing"])])]
        });
        var tags = new FakeTagService(store);
        applications = new(store, tags, new FakeAuditService(), new FakeEnvironmentService(store), new FakeCurrentUser());
        brokers = new(store, tags);
    }

    private CreateApplicationDependency Link(DependencyInteraction interaction, Guid? channel, string? subscription = null) =>
        new(app, instance, broker, TargetKind.MessageBroker, null, DependencyAuthKind.None, null, null,
            DependencySeverity.Partial, interaction, channel, subscription, "  Invoice orders  ");

    [Fact]
    public async Task OnlyAnExistingSubscriberOnTheSelectedTopicCanBeLinked()
    {
        var valid = Link(DependencyInteraction.Consumes, topic, "billing");
        foreach (var invalid in new[]
        {
            valid with { ChannelId = Guid.NewGuid() }, valid with { ChannelId = queue }, valid with { ChannelId = null },
            valid with { Subscription = "unknown" }, valid with { Interaction = DependencyInteraction.Publishes },
            valid with { Interaction = DependencyInteraction.Reads, Subscription = null },
            valid with { Purpose = new string('a', 241) }
        })
            Assert.Equal(ErrorType.Validation, (await applications.CreateDependencyAsync(invalid)).ErrorType);
        var saved = (await applications.CreateDependencyAsync(valid)).Value!;
        Assert.Equal("Invoice orders", saved.Purpose);
        Assert.Equal("billing", saved.Subscription);
        Assert.Equal(DependencySeverity.Partial, saved.Severity);
        var map = InventoryRelationships.Build(store.Current!, _ => true);
        var subscription = Assert.Single(map.Resources, n => n.Kind == ResourceType.Subscription);
        Assert.Equal("billing", subscription.Name);
        Assert.Equal($"channel-{broker}-{topic}", Assert.Single(map.Links, l => l.Source == subscription.Key).Target);
        var via = Assert.Single(map.Links, l => l.Target == subscription.Key);
        Assert.Equal(RelationshipType.ConsumesVia, via.Type);
        Assert.Equal(saved.Id, via.DependencyId);
        Assert.DoesNotContain(InventoryRelationships.Build(store.Current!, k => k == ApplicationPermissions.ReadKey).Resources,
            n => n.Kind == ResourceType.Subscription);
        Assert.Empty(SnapshotValidator.Validate(store.Current!));
        var edit = new UpdateMessageBroker(broker, "Orders", null, "RabbitMQ", env, null,
            [new("inbox", null)], [new("events", null, ["shipping"])]);
        Assert.Equal(ErrorType.Conflict, (await brokers.UpdateMessageBrokerAsync(edit)).ErrorType);
        Assert.Equal(ErrorType.Conflict, (await brokers.DeleteMessageBrokerAsync(new(broker))).ErrorType);
        Assert.True((await applications.DeleteDependencyAsync(new(app, instance, saved.Id))).IsSuccess);
        Assert.True((await brokers.UpdateMessageBrokerAsync(edit)).IsSuccess);
    }

    [Fact]
    public async Task DiscoveryConfirmationSurvivesMetadataChangesOnly()
    {
        var dep = (await applications.CreateDependencyAsync(Link(DependencyInteraction.Consumes, queue))).Value!;
        Assert.Null(dep.DiscoveryConfirmedAt);
        var at = DateTime.UtcNow;
        var source = store.Current!.Applications.Single();
        var worker = source.Instances.Single();
        await store.UpdateAsync(s => s with { Applications = [source with { Instances = [worker with {
            Dependencies = [dep with { DiscoveryConfirmedAt = at }] }] }] });
        var edit = new UpdateApplicationDependency(app, instance, dep.Id, broker, TargetKind.MessageBroker,
            null, DependencyAuthKind.None, null, null, DependencySeverity.Full, DependencyInteraction.Consumes,
            queue, Purpose: "Handle new orders");
        Assert.Equal(at, (await applications.UpdateDependencyAsync(edit)).Value!.DiscoveryConfirmedAt);
        var changed = await applications.UpdateDependencyAsync(edit with { Interaction = DependencyInteraction.Publishes });
        Assert.Null(changed.Value!.DiscoveryConfirmedAt);
        Assert.Null((await applications.UpdateDependencyAsync(edit)).Value!.DiscoveryConfirmedAt);
    }

    [Fact]
    public void SnapshotRejectsAmbiguousChannelAndSubscriptionIdentities()
    {
        var snapshot = store.Current!;
        var b = snapshot.MessageBrokers.Single();
        foreach (var invalid in new[]
        {
            b with { Queues = [new(topic, "queue", null)] },
            b with { Topics = [new(topic, "orders", null, ["billing", "billing"])] },
            b with { Topics = [new(topic, "orders", null, [" "])] }
        })
            Assert.Contains(SnapshotValidator.Validate(snapshot with { MessageBrokers = [invalid] }),
                error => error.Contains("MessageBroker"));
    }

    [Fact]
    public async Task MatchingNamesAndExplicitRenamesPreserveIdsAndForeignIdsAreRejected()
    {
        var dependency = await applications.CreateDependencyAsync(Link(DependencyInteraction.Publishes, queue));
        Assert.True(dependency.IsSuccess);
        var edit = new UpdateMessageBroker(broker, "Orders", null, "RabbitMQ", env, null,
            [new("inbox", "New description")], [new("events", "Changes", ["billing"])]);
        var updated = (await brokers.UpdateMessageBrokerAsync(edit)).Value!;
        Assert.Equal(queue, Assert.Single(updated.Queues!).Id);
        Assert.Equal(topic, Assert.Single(updated.Topics!).Id);
        var renamed = (await brokers.UpdateMessageBrokerAsync(edit with { Queues = [new("orders", null, queue)] })).Value!;
        Assert.Equal(queue, Assert.Single(renamed.Queues!).Id);
        Assert.Equal(ErrorType.Conflict, (await brokers.UpdateMessageBrokerAsync(edit with { Queues = [] })).ErrorType);
        Assert.Equal(ErrorType.Conflict, (await brokers.UpdateMessageBrokerAsync(edit with { Queues = [new("orders", null, topic)] })).ErrorType);
        Assert.False((await brokers.UpdateMessageBrokerAsync(edit with { Queues = [new("a", null, queue), new("b", null, queue)] })).IsSuccess);
        Assert.Equal(renamed, store.Current!.MessageBrokers.Single());
    }
}
