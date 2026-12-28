using Fuse.Core.Models;
using Fuse.Core.Helpers;

namespace Fuse.Core.Areas.IntegrationReviews;

public enum DiscoveryMatch { New, Documented, Linked, SelectOwner, Conflict, Unobserved }
public sealed record DiscoveryCandidate(ObservedItem Item, DiscoveryMatch Match,
    Guid? InventoryId = null, string? Reason = null, Guid? OwnerInstanceId = null);
public sealed record DiscoveryReport(DateTimeOffset CheckedAt, string Coverage, IReadOnlyList<DiscoveryCandidate> Candidates);

public sealed partial class ReviewImportService
{
    // One provider read per scan. Import previews and confirmations still re-read the
    // provider and use the same destination and identity checks as this classification.
    public async Task<Result<DiscoveryReport>> CompareAsync(ReviewSource source,
        Func<Snapshot, ImportSelection, bool> canRead, CancellationToken ct)
    {
        var observation = await ObserveAsync(source.Provider, source.Id, ct);
        var snapshot = await store.GetAsync(ct);
        if (!ReviewSources.All(snapshot).Contains(source))
            return Result<DiscoveryReport>.Failure("The connection changed during discovery. Refresh and try again.", ErrorType.Conflict);
        if (observation.Coverage is "denied" or "unavailable")
            return Result<DiscoveryReport>.Success(new(observation.CheckedAt, observation.Coverage, []));

        var candidates = new List<DiscoveryCandidate>();
        var observed = new HashSet<(string, string, string)>();
        foreach (var item in observation.Items)
        {
            ct.ThrowIfCancellationRequested();
            var selection = new ImportSelection(source.Provider, source.Id, item);
            if (!canRead(snapshot, selection)) continue;
            observed.Add((item.Kind, item.Scope, NameKey(source.Provider, item.Name)));
            if (item.Kind == "client")
            {
                var owners = snapshot.Accounts.Where(a => MatchesClient(a, item) ||
                    a.TargetKind == TargetKind.Application && a.ImportedFrom is { } origin &&
                    origin.IntegrationId == source.Id && origin.Provider == source.Provider &&
                    origin.Scope == item.Scope && origin.ExternalName == item.Name).Select(a => a.TargetId).Distinct().ToArray();
                if (owners.Length == 0)
                {
                    candidates.Add(new(item, DiscoveryMatch.SelectOwner));
                    continue;
                }
                if (owners.Length > 1)
                {
                    candidates.Add(new(item, DiscoveryMatch.Conflict, Reason: "This client has multiple documented owners."));
                    continue;
                }
                selection = selection with { InstanceId = owners[0] };
            }

            var result = Prepare(snapshot, selection, source);
            if (result.Value is not {} preview)
            {
                candidates.Add(new(item, DiscoveryMatch.Conflict, Reason: result.Error));
                continue;
            }
            var match = preview.ExistingId is null ? DiscoveryMatch.New
                : preview.RecordOrigin ? DiscoveryMatch.Documented : DiscoveryMatch.Linked;
            candidates.Add(new(item, match, preview.ExistingId, OwnerInstanceId: selection.InstanceId));
        }

        // Missing visibility never deletes or detaches a manual record, even after a
        // complete read. Only flag previous imports of this exact source and scope.
        void AddPrevious(Guid id, string kind, InventoryOrigin? origin)
        {
            if (origin is null || origin.IntegrationId != source.Id || origin.Provider != source.Provider ||
                observed.Contains((kind, origin.Scope, NameKey(source.Provider, origin.ExternalName)))) return;
            var item = new ObservedItem(kind, origin.ExternalName, origin.Scope, "unknown", origin.NativeId);
            var selection = new ImportSelection(source.Provider, source.Id, item);
            if (!observation.CanEstablishAbsence(item) || !canRead(snapshot, selection) || Origin(snapshot, selection).ResourceFingerprint != origin.ResourceFingerprint) return;
            candidates.Add(new(item, DiscoveryMatch.Unobserved, id,
                "Previously imported but absent from this result. Check the connection and visibility before changing inventory."));
        }
        foreach (var account in snapshot.Accounts)
            AddPrevious(account.Id, source.Provider == "keycloak" ? "client" : "account", account.ImportedFrom);
        if (source.Provider is "rabbitmq" or "servicebus")
            foreach (var queue in snapshot.MessageBrokers.FirstOrDefault(b => b.Id == source.TargetId)?.Queues ?? [])
                AddPrevious(queue.Id, "queue", queue.ImportedFrom);

        return Result<DiscoveryReport>.Success(new(observation.CheckedAt, observation.Coverage, candidates));
    }
}
