using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

internal static class DiscoveryRules
{
    public static string Scope(Snapshot s, ReviewSource source) =>
        ReviewSources.Scope(s, new(source.Provider, source.Id, "", null, []));

    public static Guid? EnvironmentId(Snapshot s, ReviewSource source) => source.Provider switch
    {
        "postgresql" => s.DataStores.FirstOrDefault(d => d.Id == source.TargetId)?.EnvironmentId,
        "rabbitmq" => s.MessageBrokers.FirstOrDefault(b => b.Id == source.TargetId)?.EnvironmentId,
        _ => null
    };

    public static bool SameDestination(Snapshot s, DiscoverySchedule plan, ReviewSource source) =>
        plan.Provider == source.Provider && plan.IntegrationId == source.Id &&
        plan.Scope == Scope(s, source) && plan.EnvironmentId == EnvironmentId(s, source);

    public static bool SameSource(Snapshot s, DiscoverySchedule plan, ReviewSource source) =>
        plan.ConnectionVersion == source.UpdatedAt && SameDestination(s, plan, source);

    public static string? Blocked(Snapshot s, DiscoverySchedule plan, ReviewSource? source)
    {
        if (source is null) return "Connection removed. Delete this schedule or restore the connection.";
        if (!SameSource(s, plan, source)) return "Connection changed. Review the destination and save the schedule again.";
        var grants = DiscoveryAccess.Grants(s, plan.OwnerId);
        if (!DiscoveryAccess.Configure(source, grants) || plan.AutoAcceptAfter > 0 && !DiscoveryAccess.Automate(source, grants))
            return "Schedule owner lost access. Save again with an authorised account.";
        if (plan.AutoAcceptAfter > 0 && (plan.Trusted.Count == 0 || plan.Trusted.Except(Options(s, source)).Any()))
            return "A trusted record changed. Check the selected records and save again.";
        return plan.Suspension;
    }

    // Pin both the inventory record and its import provenance. A matching name
    // on a newly created account, broker or vhost is not a grant.
    public static TrustedInventory[] Options(Snapshot s, ReviewSource source)
    {
        if (EnvironmentId(s, source) is not Guid env || env == Guid.Empty) return [];
        var scope = Scope(s, source);
        bool Imported(InventoryOrigin? origin, string? name) => origin is not null && origin.Provider == source.Provider &&
            origin.IntegrationId == source.Id && origin.ResourceFingerprint == scope && name == origin.ExternalName &&
            !string.IsNullOrWhiteSpace(name);
        IEnumerable<TrustedInventory> options = source.Provider switch
        {
            "postgresql" => s.Accounts.Where(a => a.TargetKind == TargetKind.DataStore && a.TargetId == source.TargetId &&
                a.AuthKind == AuthKind.UserPassword && Imported(a.ImportedFrom, a.UserName))
                .Select(a => new TrustedInventory(a.Id, a.UserName!, a.ImportedFrom!.Scope, a.ImportedFrom.RecordedAt)),
            "rabbitmq" => (s.MessageBrokers.FirstOrDefault(b => b.Id == source.TargetId)?.Queues ?? [])
                .Where(q => Imported(q.ImportedFrom, q.Name))
                .Select(q => new TrustedInventory(q.Id, q.Name, q.ImportedFrom!.Scope, q.ImportedFrom.RecordedAt)),
            _ => []
        };
        return options.OrderBy(o => o.Name, StringComparer.Ordinal).ToArray();
    }

    public static string? Ineligible(Snapshot s, DiscoverySchedule plan, DiscoveryCandidate candidate, ApplicationLink link)
    {
        if (plan.Provider is not ("postgresql" or "rabbitmq") || plan.AutoAcceptAfter is < 2 or > 5)
            return "Manual review only.";
        if (link.Disposition != LinkDisposition.Suggested)
            return "Check the existing dependency.";
        if (candidate.Match != DiscoveryMatch.Linked || candidate.InventoryId is not Guid id ||
            !plan.Trusted.Any(o => o.Id == id && o.Name == link.Item.Name && o.Scope == link.Item.Scope))
            return "This record is outside the rule.";
        if (!link.Exclusive)
            return "The live activity is not a unique pairing.";
        if (candidate.Item.Coverage != "complete")
            return "Visibility is limited.";
        if (s.Applications.SelectMany(a => a.Instances).Any(i => i.Id != link.InstanceId &&
            i.Dependencies.Any(d => plan.Provider == "rabbitmq" ? d.ChannelId == id : d.AccountId == id)))
            return "Another application already uses this record.";
        return null;
    }
}
