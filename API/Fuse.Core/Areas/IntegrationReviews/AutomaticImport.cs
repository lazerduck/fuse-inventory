using Fuse.Core.Helpers;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed partial class ReviewImportService
{
    // Only the scheduled worker enters this path. A live re-read is required
    // after the qualifying scan, followed by a final check under the store lock.
    internal async Task<Result<ImportReceipt>> AutoAcceptAsync(DiscoverySchedule plan, DiscoveryFinding row,
        TimeProvider clock, CancellationToken ct)
    {
        var selection = new ImportSelection(plan.Provider, plan.IntegrationId, row.Candidate.Item, row.Link?.InstanceId,
            plan.Provider == "rabbitmq" ? DependencyInteraction.Consumes : DependencyInteraction.DependsOn,
            RequireEvidence: true, FindingId: row.Id, FindingRevision: row.Revision);
        bool Ready(Snapshot s)
        {
            var current = s.DiscoverySchedules.FirstOrDefault(p => p.Id == plan.Id && p.Revision == plan.Revision && p.RunId == plan.RunId);
            return current is { Paused: false, IntervalMinutes: >= 15, AutoAcceptAfter: >= 2 and <= 5,
                LastRun: { Scheduled: true, Coverage: "complete", ActivityCoverage: "visible", Truncated: false } }
                && current.Running(clock.GetUtcNow()) && DiscoveryRules.Blocked(s, current, Source(s, selection)) is null
                && DiscoveryQueue.Find(current, selection) is { Decision: DiscoveryDecision.Pending, Current: true,
                    ManualOnly: false, RuleNote: null, Link.Disposition: LinkDisposition.Suggested } finding
                && finding.Consecutive >= current.AutoAcceptAfter;
        }

        var refused = Result<ImportReceipt>.Failure("The match requires manual review.", ErrorType.Conflict);
        if (!Ready(await store.GetAsync(ct))) return refused;
        var (observed, activity) = await CheckAsync(selection, ct, automatic: true);
        if (observed.Value is not { ExistingId: not null, LinkDependency: true, RecordOrigin: false } preview ||
            activity is not { Coverage: "visible" } || preview.ExistingId != row.Candidate.InventoryId ||
            preview.Selection != selection || preview.EnvironmentId != plan.EnvironmentId ||
            preview.Application != row.Link?.Application || preview.Destination != row.Link?.Destination) return refused;

        bool Allowed(Snapshot s, ImportPreview change)
        {
            if (!Ready(s) || !DiscoveryAccess.Write(change, DiscoveryAccess.Grants(s, plan.OwnerId))) return false;
            var link = ApplicationLinks.Resolve(s, Source(s, selection)!, [row.Candidate], activity).Matches
                .FirstOrDefault(l => l.InstanceId == selection.InstanceId);
            return link is not null && DiscoveryRules.Ineligible(s, plan, row.Candidate, link) is null;
        }
        return await CommitAsync(preview, preview, activity, Allowed, plan, ct);
    }
}
