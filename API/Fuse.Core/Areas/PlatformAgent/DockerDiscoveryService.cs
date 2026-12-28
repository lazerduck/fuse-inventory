using System.Security.Cryptography;
using System.Text.Json;
using Fuse.AgentProtocol;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.PlatformAgent;

public enum DockerMatch { Suggested, Ambiguous, Unmatched, Conflict, Linked, Inactive }

public sealed record DockerCandidate(string ContainerId, string Name, string Image, string? Project, string? Service,
    DockerMatch Match, string Reason, Guid? InstanceId = null, Guid[]? Options = null);
public sealed record DockerMissing(Guid InstanceId, int Count, DateTime LastConfirmedAt);
public sealed record DockerHostView(AgentTarget Target, string Platform, string? Node, string Coverage,
    DateTime LastSeenAt, DateTime? CheckedAt, DateTime? ObservedAt, IReadOnlyList<DockerCandidate> Candidates,
    IReadOnlyList<DockerMissing> Unobserved);
public sealed record DockerSelection(AgentTarget Target, string ContainerId, Guid InstanceId);
public sealed record DockerLinkPlan(DockerSelection Selection, Guid WorkloadId, Guid SourceId, string Workload, string Image,
    string Platform, string? Node, Guid ApplicationId, string Application, Guid EnvironmentId, bool SetPlatform, string Reason);
public sealed record DockerReceipt(Guid InstanceId, Guid PlatformId, bool Linked);

public sealed class DockerDiscoveryService(IAgentReportingStore agents, IFuseStore store, IAuditService audit, ICurrentUser user)
{
    public IReadOnlyList<DockerHostView> Discover(Snapshot inventory)
    {
        var index = new InventoryIndex(inventory);
        var results = new List<DockerHostView>();
        foreach (var host in agents.DockerHosts())
        {
            if (!host.Target.ExistsIn(inventory)) continue;
            var (platform, node) = Names(inventory, host.Target);
            var candidates = new List<DockerCandidate>();
            var seen = new HashSet<Guid>();
            foreach (var group in host.Items.GroupBy(item => Identity(host, item)))
            {
                seen.Add(group.Key);
                var match = index.Match(host, group.Key, group);
                foreach (var item in group)
                    candidates.Add(new(item.ContainerId, item.Name, item.Image, item.Project, item.Service,
                        match.Match, match.Reason, match.InstanceId, match.Options));
            }
            results.Add(new(host.Target, platform, node, host.Coverage, host.LastSeenAt, host.CheckedAt, host.ObservedAt,
                candidates, index.Unobserved(host, seen)));
        }
        return results.OrderBy(x => x.Platform).ThenBy(x => x.Node).ToArray();
    }

    private static (string, string?) Names(Snapshot inventory, AgentTarget target)
    {
        var platform = inventory.Platforms.Single(p => p.Id == target.PlatformId);
        return (platform.DisplayName, platform.Nodes?.FirstOrDefault(n => n.Id == target.NodeId)?.DisplayName);
    }

    // Replicas of a Compose service share an identity across container replacement. Standalone
    // containers use their exact name. Re-pairing a host starts a separate source of evidence.
    private static Guid Identity(DockerObservation host, DockerWorkload item)
    {
        var identity = item is { Project: not null, Service: not null }
            ? new[] { "compose", item.Project, item.Service } : ["container", item.Name];
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { host.EnrollmentId, host.Target, identity });
        return new Guid(SHA256.HashData(bytes).AsSpan(0, 16));
    }

    // Store a one-way reference to the reporting source so a different node
    // or a newly paired agent can never establish absence on the original host.
    private static Guid SourceId(DockerObservation host)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { host.EnrollmentId, host.Target });
        return new Guid(SHA256.HashData(bytes).AsSpan(0, 16));
    }

    private sealed record Resolution(DockerMatch Match, string Reason, Guid? InstanceId = null, Guid[]? Options = null);
    private sealed record Entry(Models.Application Application, ApplicationInstance Instance);
    private sealed class InventoryIndex
    {
        public readonly Dictionary<Guid, Entry> Instances;
        private readonly ILookup<string, Entry> names;
        private readonly ILookup<Guid, Guid> evidence;
        private readonly ILookup<Guid?, (ApplicationInstance Instance, DockerHostingEvidence Evidence)> bySource;

        public InventoryIndex(Snapshot inventory)
        {
            Instances = inventory.Applications.SelectMany(a => a.Instances.Select(i => new Entry(a, i)))
                .GroupBy(e => e.Instance.Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
            names = Instances.Values.ToLookup(e => e.Application.Name, StringComparer.OrdinalIgnoreCase);
            var associations = Instances.Values.SelectMany(e => (e.Instance.DockerEvidence ?? [])
                .Select(d => (e.Instance, Evidence: d))).ToArray();
            evidence = associations.ToLookup(x => x.Evidence.WorkloadId, x => x.Instance.Id);
            bySource = associations.ToLookup(x => x.Evidence.SourceId);
        }

        public DockerMissing[] Unobserved(DockerObservation host, HashSet<Guid> seen)
        {
            if (host.Coverage != "complete") return [];
            return bySource[SourceId(host)]
                .Where(row => row.Instance.PlatformId == host.Target.PlatformId && !seen.Contains(row.Evidence.WorkloadId))
                .GroupBy(row => row.Instance.Id)
                .Select(group => new DockerMissing(group.Key, group.Count(), group.Max(row => row.Evidence.ConfirmedAt)))
                .ToArray();
        }

        public Resolution Match(DockerObservation host, Guid key, IEnumerable<DockerWorkload> group)
        {
            if (!host.CanLink) return new(DockerMatch.Inactive, "Last successful observation. Wait for a current report.");
            var hints = group.Where(w => w.InstanceId.HasValue).Select(w => w.InstanceId!.Value).Distinct().ToArray();
            var known = evidence[key].Distinct().ToArray();
            if (group.Any(w => w.InvalidHint))
                return new(DockerMatch.Conflict, "The instance label is invalid. Use an existing instance ID.");
            if (hints.Length > 1 || known.Length > 1 || (known.Length == 1 && hints.Length == 1 && hints[0] != known[0]))
                return new(DockerMatch.Conflict, "This service has conflicting labels or a different saved association.");
            if (known.Length == 1 && Instances[known[0]].Instance.PlatformId == host.Target.PlatformId)
                return new(DockerMatch.Linked, "Confirmed from this reporting host.", known[0]);
            if (hints.Length == 1)
                return Instances.TryGetValue(hints[0], out var entry) ? Suggest(entry, "Matches the instance label.")
                    : new(DockerMatch.Conflict, "The labelled instance is missing or its ID is ambiguous.");

            var first = group.First();
            var name = first.Service ?? first.Name;
            var matches = names[name].ToArray();
            return matches.Length switch
            {
                0 => new(DockerMatch.Unmatched, "Choose the instance running this workload."),
                1 => Suggest(matches[0], first.Service is null ? "Matches the container name." : "Matches the Compose service name."),
                _ => new(DockerMatch.Ambiguous, "Several instances match this name. Choose the correct environment.",
                    Options: matches.Select(e => e.Instance.Id).ToArray())
            };

            Resolution Suggest(Entry entry, string reason)
            {
                if (entry.Instance.PlatformId is Guid existing && existing != host.Target.PlatformId)
                    return new(DockerMatch.Conflict, "Already hosted elsewhere. Check the instance before moving it.", entry.Instance.Id);
                return new(DockerMatch.Suggested, reason, entry.Instance.Id);
            }
        }
    }

    public Result<DockerLinkPlan> Preview(Snapshot inventory, DockerSelection selection)
    {
        if (selection.Target is null || !selection.Target.ExistsIn(inventory))
            return Result<DockerLinkPlan>.Failure("The reporting host is no longer in inventory.", ErrorType.NotFound);
        var host = agents.DockerHosts(selection.Target).SingleOrDefault();
        var item = host?.Items.FirstOrDefault(w => w.ContainerId == selection.ContainerId);
        if (item is null || host is not { CanLink: true })
            return Result<DockerLinkPlan>.Failure("No current report for this workload. Refresh discovery.", ErrorType.Conflict);

        var key = Identity(host, item);
        var index = new InventoryIndex(inventory);
        if (!index.Instances.TryGetValue(selection.InstanceId, out var entry))
            return Result<DockerLinkPlan>.Failure("Select an existing application instance.", ErrorType.NotFound);
        var match = index.Match(host, key, host.Items.Where(w => Identity(host, w) == key));
        if (match.Match == DockerMatch.Conflict)
            return Result<DockerLinkPlan>.Failure(match.Reason, ErrorType.Conflict);
        if ((match.InstanceId.HasValue && match.InstanceId != selection.InstanceId) ||
            (match.Options is not null && !match.Options.Contains(selection.InstanceId)))
            return Result<DockerLinkPlan>.Failure("The selected instance does not match this observation.", ErrorType.Conflict);
        if (entry.Instance.PlatformId is Guid existing && existing != host.Target.PlatformId)
            return Result<DockerLinkPlan>.Failure("This instance is already hosted elsewhere. Check it before moving it.", ErrorType.Conflict);

        var (platform, node) = Names(inventory, selection.Target);
        return Result<DockerLinkPlan>.Success(new(selection, key, SourceId(host), item.Name, item.Image, platform, node,
            entry.Application.Id, entry.Application.Name, entry.Instance.EnvironmentId, entry.Instance.PlatformId is null, match.Reason));
    }

    public async Task<Result<DockerReceipt>> ApplyAsync(DockerLinkPlan approved, Func<Snapshot, bool> allowed, CancellationToken ct)
    {
        var selection = approved.Selection;
        var result = Result<DockerReceipt>.Failure("The observation or instance changed. Preview again.", ErrorType.Conflict);
        await store.UpdateAsync(s =>
        {
            if (!allowed(s))
            {
                result = Result<DockerReceipt>.Failure("Permission to link this workload changed.", ErrorType.Unauthorized);
                return s;
            }
            var plan = Preview(s, selection).Value;
            if (plan is null || plan.WorkloadId != approved.WorkloadId) return s;
            var app = s.Applications.Single(a => a.Id == plan.ApplicationId);
            var instance = app.Instances.Single(i => i.Id == selection.InstanceId);
            var evidence = instance.DockerEvidence ?? [];
            var platformId = selection.Target.PlatformId;
            if (instance.PlatformId == platformId && evidence.Any(e => e.WorkloadId == plan.WorkloadId))
            {
                result = Result<DockerReceipt>.Success(new(instance.Id, platformId, false));
                return s;
            }
            if (plan != approved) return s;
            var now = DateTime.UtcNow;
            var updated = instance with
            {
                PlatformId = platformId, UpdatedAt = now,
                DockerEvidence = [.. evidence, new(plan.WorkloadId, now, plan.SourceId)]
            };
            var changed = app with
            {
                Instances = app.Instances.Select(i => i.Id == updated.Id ? updated : i).ToArray(),
                UpdatedAt = now
            };
            result = Result<DockerReceipt>.Success(new(updated.Id, platformId, true));
            return s with { Applications = s.Applications.Select(a => a.Id == app.Id ? changed : a).ToArray() };
        }, ct);
        if (result.Value is { Linked: true })
            await audit.LogAsync(AuditHelper.CreateLog(AuditAction.DockerWorkloadLinked, AuditArea.Application,
                user.UserName, user.UserId, selection.InstanceId, new { approved.ApplicationId, selection.Target,
                    approved.WorkloadId, approved.SetPlatform }), ct);
        return result;
    }
}
