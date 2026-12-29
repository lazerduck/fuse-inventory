using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

internal static class DiscoveryQueue
{
    private const int Limit = 500;

    private readonly record struct Key(string Kind, string Name, string Scope, string? NativeId, Guid? Instance);

    public static DiscoverySchedule Reconcile(Snapshot s, DiscoverySchedule plan, DiscoveryReport report,
        DateTimeOffset now, bool scheduled)
    {
        Key Identity(ObservedItem item, Guid? instance) => new(item.Kind, ReviewImportService.NameKey(plan.Provider, item.Name),
            item.Scope, item.NativeId, instance);
        var prior = plan.Findings.ToDictionary(f => Identity(f.Candidate.Item, f.Link?.InstanceId));
        var rows = new List<DiscoveryFinding>();
        var seen = new HashSet<Key>();
        var activity = report.ApplicationLinks;
        var links = (activity?.Matches ?? []).ToLookup(l => l.Item);
        var run = new DiscoveryRun(now, scheduled, report.Coverage, activity?.Coverage, false);
        foreach (var candidate in report.Candidates)
        {
            var itemLinks = links[candidate.Item];
            foreach (var link in itemLinks)
                Observe(candidate, link, link.Disposition == LinkDisposition.Documented);
            // A suggestion already previews the account/queue and the dependency
            // together. Don't ask for the same import twice.
            if (candidate.Match == DiscoveryMatch.Linked || plan.IncludeInventory && !itemLinks.Any())
                Observe(candidate, null, candidate.Match == DiscoveryMatch.Linked);
        }

        void Observe(DiscoveryCandidate candidate, ApplicationLink? link, bool resolved)
        {
            var key = Identity(candidate.Item, link?.InstanceId);
            if (!seen.Add(key)) return;
            prior.Remove(key, out var old);
            if (resolved && old is null) return;
            if (rows.Count >= Limit)
            {
                run = run with { Truncated = true };
                if (old is not null) prior[key] = old;
                return;
            }
            if (old is not null && (resolved || old.Decision == DiscoveryDecision.Dismissed))
            {
                var closed = resolved && old.Decision is DiscoveryDecision.Pending or DiscoveryDecision.Dismissed;
                rows.Add(old with {
                    Current = true, LastSeen = now, Sightings = old.Sightings + 1,
                    Decision = closed ? DiscoveryDecision.Resolved : old.Decision,
                    DecidedAt = closed ? now : old.DecidedAt,
                    RuleNote = closed ? "Saved outside this queue." : old.RuleNote,
                    Candidate = closed || old.Decision == DiscoveryDecision.Dismissed ? candidate : old.Candidate,
                    Link = old.Decision == DiscoveryDecision.Dismissed ? link : old.Link,
                    Revision = closed ? Guid.NewGuid() : old.Revision
                });
                return;
            }

            // If someone removed an accepted relationship in inventory, never
            // recreate it on the next pass without a fresh human decision.
            var manual = old is { ManualOnly: true } || old?.Decision is
                DiscoveryDecision.Accepted or DiscoveryDecision.AutoAccepted or DiscoveryDecision.Resolved;
            var reason = old?.ManualOnly == true ? old.RuleNote ?? "Held for manual review."
                : manual ? "Previously documented. Review the change manually."
                : plan.AutoAcceptAfter == 0 || link is null ? null
                : report.Coverage != "complete" || activity?.Coverage != "visible" ? "Incomplete scan. Review manually."
                : DiscoveryRules.Ineligible(s, plan, candidate, link);
            var same = old is { Current: true } && old.Candidate.InventoryId == candidate.InventoryId &&
                old.Link?.Application == link?.Application && old.Link?.Destination == link?.Destination;
            var eligible = plan.AutoAcceptAfter > 0 && !plan.Paused && link is not null && reason is null;
            var count = eligible
                ? Math.Min(plan.AutoAcceptAfter, (same ? old!.Consecutive : 0) + (scheduled ? 1 : 0))
                : 0;
            rows.Add(new(old?.Id ?? Guid.NewGuid(), Guid.NewGuid(), candidate, link,
                DiscoveryDecision.Pending, true, old?.FirstSeen ?? now, now, (old?.Sightings ?? 0) + 1,
                count, reason, ManualOnly: manual));
        }

        // Losing visibility invalidates a pending preview. It never deletes a
        // dependency or erases the last observation or the reviewer's decision.
        if (run.Truncated)
            rows = rows.Select(f => f.Decision == DiscoveryDecision.Pending
                ? f with { Consecutive = 0, RuleNote = "Result limit reached. Review manually." } : f).ToList();
        var history = prior.Values.OrderByDescending(f => f.LastSeen).Take(Limit).Select(f =>
            f.Current ? f with { Current = false, Revision = Guid.NewGuid(), Consecutive = 0 } : f);
        return plan with {
            Findings = [.. rows, .. history], LastRun = run,
            LastComplete = !run.Truncated && report.Coverage == "complete" && activity?.Coverage is null or "visible"
                ? now : plan.LastComplete
        };
    }

    public static DiscoveryFinding? Find(DiscoverySchedule plan, ImportSelection selection) =>
        plan.Findings.FirstOrDefault(f => f.Id == selection.FindingId && f.Revision == selection.FindingRevision);

    public static bool Current(Snapshot s, ReviewSource source, ImportSelection selection)
    {
        if (!selection.FindingId.HasValue) return !selection.FindingRevision.HasValue;
        var plan = s.DiscoverySchedules.FirstOrDefault(p => p.IntegrationId == source.Id && p.Provider == source.Provider);
        return plan is not null && DiscoveryRules.SameSource(s, plan, source) &&
            Find(plan, selection) is { } row && Matches(row, selection);
    }

    private static bool Matches(DiscoveryFinding row, ImportSelection selection)
    {
        if (!row.Current || row.Decision != DiscoveryDecision.Pending || row.Candidate.Item != selection.Item ||
            row.Candidate.Match is DiscoveryMatch.Conflict or DiscoveryMatch.Unobserved) return false;
        if (row.Link is { } link)
            return link.Disposition == LinkDisposition.Suggested && selection.RequireEvidence && selection.InstanceId == link.InstanceId;
        return !selection.RequireEvidence && (row.Candidate.OwnerInstanceId is null || row.Candidate.OwnerInstanceId == selection.InstanceId);
    }

    public static Snapshot Accept(Snapshot s, ReviewSource source, ImportSelection selection, Guid inventoryId,
        Guid? dependencyId, DateTimeOffset now, bool automatic, out Guid? findingId)
    {
        findingId = null;
        var plan = s.DiscoverySchedules.FirstOrDefault(p => p.Provider == source.Provider && p.IntegrationId == source.Id);
        if (plan is null || !DiscoveryRules.SameSource(s, plan, source)) return s;
        // A user can also confirm the same evidence from Connections or Relationships.
        // Never use a loose name match or override an explicit dismissal.
        var finding = selection.FindingId.HasValue ? Find(plan, selection)
            : plan.Findings.FirstOrDefault(row => Matches(row, selection));
        if (finding is null) return s;
        findingId = finding.Id;
        var approved = finding with {
            Revision = Guid.NewGuid(), DecidedAt = now, DependencyId = dependencyId,
            Candidate = finding.Candidate with { InventoryId = inventoryId, OwnerInstanceId =
                selection.Item.Kind == "client" ? selection.InstanceId : finding.Candidate.OwnerInstanceId },
            Decision = automatic ? DiscoveryDecision.AutoAccepted : DiscoveryDecision.Accepted,
            RuleNote = automatic ? $"Verified again after {finding.Consecutive} scheduled scans." : null
        };
        return Replace(s, plan with { Findings = plan.Findings.Select(f => f.Id == finding.Id ? approved : f).ToArray() });
    }

    public static Snapshot Replace(Snapshot s, DiscoverySchedule plan) =>
        s with { DiscoverySchedules = s.DiscoverySchedules.Select(p => p.Id == plan.Id ? plan : p).ToArray() };
}
