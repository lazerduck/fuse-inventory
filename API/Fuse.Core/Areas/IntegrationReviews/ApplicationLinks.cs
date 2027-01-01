using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

public enum LinkDisposition { Suggested, Documented, CheckExisting }

public sealed record ApplicationLink(ObservedItem Item, Guid InstanceId, string Application,
    string Destination, LinkDisposition Disposition, int Observations)
{
    // Computed afresh from the full signal set, never accepted from the wire or stored.
    internal bool Exclusive { get; init; }
}
public sealed record ApplicationLinkReport(string Coverage, DateTimeOffset CheckedAt,
    int Unmatched, int Ambiguous, IReadOnlyList<ApplicationLink> Matches);

// These two types stay inside the inspector. Client-supplied strings are untrusted and
// may contain arbitrary data. Only already visible names and IDs leave the resolver.
public sealed record ClientSignal(string ItemName, string Client);
public sealed record ClientActivity(string Coverage, IReadOnlyList<ClientSignal> Signals);

public static class ApplicationLinks
{
    // Recognise "order-worker", "order_worker" and "Order Worker". Preserve token
    // boundaries. No substring, suffix, account-name or cross-environment guesses.
    private static string Key(string value) => string.Join(' ', value.Split(
        [' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public static ApplicationLinkReport Resolve(Snapshot snapshot, ReviewSource source,
        IReadOnlyList<DiscoveryCandidate> candidates, ClientActivity activity)
    {
        if (activity.Coverage is not ("visible" or "limited"))
            return new(activity.Coverage, DateTimeOffset.UtcNow, 0, 0, []);

        var (kind, destination, environment) = source.Provider switch
        {
            "postgresql" when snapshot.DataStores.FirstOrDefault(d => d.Id == source.TargetId) is {} db =>
                ("account", db.Name, (Guid?)db.EnvironmentId),
            "rabbitmq" when snapshot.MessageBrokers.FirstOrDefault(b => b.Id == source.TargetId) is {} broker =>
                ("queue", broker.Name, (Guid?)broker.EnvironmentId),
            "keycloak" => ("client", source.Name, null),
            _ => ("", "", null)
        };
        if (kind.Length == 0 || environment == Guid.Empty)
            return new("unavailable", DateTimeOffset.UtcNow, 0, 0, []);

        var instances = snapshot.Applications.SelectMany(a => a.Instances, (app, node) => (app, node)).ToArray();
        var duplicates = instances.CountBy(i => i.node.Id).Where(g => g.Value > 1).Select(g => g.Key).ToHashSet();
        var byName = instances.Where(i => !environment.HasValue || i.node.EnvironmentId == environment)
            .ToLookup(i => Key(i.app.Name), StringComparer.Ordinal);
        var visible = candidates.Where(c => c.Item.Kind == kind && c.Match != DiscoveryMatch.Unobserved)
            .ToLookup(c => c.Item.Name, StringComparer.Ordinal);
        var unmatched = 0;
        var ambiguous = 0;
        var matches = new List<ApplicationLink>();
        var pairs = activity.Signals.GroupBy(s => (s.ItemName, Client: Key(s.Client))).ToArray();
        var itemsPerClient = pairs.ToLookup(g => g.Key.Client);
        var clientsPerItem = pairs.ToLookup(g => g.Key.ItemName);
        foreach (var group in pairs)
        {
            var items = visible[group.Key.ItemName].Take(2).ToArray();
            var owners = byName[group.Key.Client].Take(2).ToArray();
            // Do not even count activity for an item outside the visible listing.
            if (items.Length == 0) continue;
            if (owners.Length == 0 || group.Key.Client.Length == 0)
            {
                unmatched += group.Count();
                continue;
            }
            if (items.Length != 1 || items[0].Match == DiscoveryMatch.Conflict || owners.Length != 1 ||
                owners[0].node.Id == Guid.Empty || duplicates.Contains(owners[0].node.Id))
            {
                ambiguous += group.Count();
                continue;
            }
            var (app, instance) = owners[0];
            var candidate = items[0];
            var disposition = State(instance, candidate, source);
            matches.Add(new(candidate.Item, instance.Id, app.Name, destination, disposition, group.Count())
            {
                Exclusive = activity.Coverage == "visible" && itemsPerClient[group.Key.Client].Count() == 1
                    && clientsPerItem[group.Key.ItemName].Count() == 1
            });
        }
        return new(activity.Coverage, DateTimeOffset.UtcNow, unmatched, ambiguous,
            matches.OrderBy(m => m.Application, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Item.Name, StringComparer.Ordinal).ToArray());
    }

    private static LinkDisposition State(ApplicationInstance instance, DiscoveryCandidate candidate, ReviewSource source)
    {
        if (source.Provider == "keycloak")
            return candidate.OwnerInstanceId is not Guid owner ? LinkDisposition.Suggested :
                owner == instance.Id ? LinkDisposition.Documented : LinkDisposition.CheckExisting;

        var queue = source.Provider == "rabbitmq";
        var dependencies = instance.Dependencies.Where(d => d.TargetId == source.TargetId &&
            d.TargetKind == (queue ? TargetKind.MessageBroker : TargetKind.DataStore)).ToArray();
        if (candidate.InventoryId is Guid id && dependencies.Any(d => queue
                ? d.ChannelId == id && d.Interaction == DependencyInteraction.Consumes
                : d.AuthKind == DependencyAuthKind.Account && d.AccountId == id))
            return LinkDisposition.Documented;
        // A different queue is independent. A broker-wide link or a different role
        // on the same database needs judgement before adding another dependency.
        return dependencies.Any(d => !queue || !d.ChannelId.HasValue || d.ChannelId == candidate.InventoryId)
            ? LinkDisposition.CheckExisting : LinkDisposition.Suggested;
    }
}
