using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Audit;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Microsoft.Extensions.Logging;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed partial class DiscoveryScheduleService(IFuseStore store, ReviewImportService imports, ICurrentUser user,
    IAuditService audit, TimeProvider clock, ILogger<DiscoveryScheduleService> logger)
{
    private const string Denied = "Sign in with the required discovery and connection permissions.";
    private const string Changed = "Discovery changed. Refresh the page and try again.";
    private static ReviewSource? Source(Snapshot s, DiscoverySchedule plan) =>
        ReviewSources.All(s).FirstOrDefault(x => x.Id == plan.IntegrationId && x.Provider == plan.Provider);

    private static Func<string, bool> Operator(Snapshot s, Guid? actor, Func<string, bool> can)
    {
        var grants = DiscoveryAccess.Grants(s, actor);
        return key => grants(key) && can(key);
    }

    public IReadOnlyList<DiscoveryConnection> Board(Snapshot s, Guid? actor, Func<string, bool> can)
    {
        var granted = Operator(s, actor, can);
        var rows = new List<DiscoveryConnection>();
        foreach (var source in ReviewSources.All(s))
        {
            if (!DiscoveryAccess.Read(DiscoveryAccess.Probe(source.Provider, source.Id), can)) continue;
            var plan = s.DiscoverySchedules.FirstOrDefault(x => x.Provider == source.Provider && x.IntegrationId == source.Id);
            var configure = DiscoveryAccess.Configure(source, granted);
            var automate = DiscoveryAccess.Automate(source, granted);
            var view = plan is null ? null : View(plan, DiscoveryRules.Blocked(s, plan, source), automate);
            var findings = plan?.Findings.Where(f => DiscoveryAccess.Visible(plan, f, can)).ToArray() ?? [];
            rows.Add(new(source, configure, automate, configure, automate ? DiscoveryRules.Options(s, source) : [], view, findings));
        }
        // Keep deleted connections manageable without exposing the old findings.
        foreach (var plan in s.DiscoverySchedules.Where(p => Source(s, p) is null))
        {
            var removed = new ReviewSource(plan.Provider, plan.IntegrationId, "Removed connection", null, plan.ConnectionVersion);
            if (DiscoveryAccess.Configure(removed, granted))
                rows.Add(new(removed, true, false, false, [], View(plan, DiscoveryRules.Blocked(s, plan, null)), [], Removed: true));
        }
        return rows.OrderBy(r => r.Source.Name, StringComparer.OrdinalIgnoreCase).ToArray();

        DiscoveryScheduleView View(DiscoverySchedule p, string? suspension, bool showRule = false) =>
            new(p.Id, p.Revision, p.IntervalMinutes, p.IncludeInventory, p.Paused, p.AutoAcceptAfter,
                showRule ? p.Trusted.Select(t => t.Id).ToArray() : [], suspension is null ? p.NextRun : null,
                can(ApplicationPermissions.ReadKey) || p.LastRun is null ? p.LastRun : p.LastRun with { ActivityCoverage = null },
                p.LastComplete, p.Running(clock.GetUtcNow()), suspension);
    }

    public async Task<Result> SaveAsync(SaveDiscoverySchedule input, Func<Snapshot, string, bool> can, CancellationToken ct)
    {
        if (input.IntervalMinutes != 0 && input.IntervalMinutes is < 15 or > 10080 || input.Paused && input.IntervalMinutes == 0)
            return Result.Failure("Choose manual scans or an interval from 15 minutes to 7 days.");
        if (!input.IncludeInventory && !DiscoveryAccess.SupportsLinks(input.Provider))
            return Result.Failure("This connection can only discover inventory.");
        var ids = input.TrustedIds?.Distinct().ToArray() ?? [];
        if (input.AutoAcceptAfter == 0 ? ids.Length != 0 :
            input.IntervalMinutes == 0 || input.AutoAcceptAfter is < 2 or > 5 || ids.Length is < 1 or > 50)
            return Result.Failure("Auto-accept needs a schedule, 2–5 consecutive checks and 1–50 trusted records.");

        var result = Result.Failure(Denied, ErrorType.Unauthorized);
        DiscoverySchedule? saved = null;
        await store.UpdateAsync(s =>
        {
            var source = ReviewSources.All(s).FirstOrDefault(x => x.Id == input.IntegrationId && x.Provider == input.Provider);
            var grants = Operator(s, user.UserId, key => can(s, key));
            if (source is null || user.UserId is not Guid owner || !DiscoveryAccess.Configure(source, grants)
                || input.AutoAcceptAfter > 0 && !DiscoveryAccess.Automate(source, grants)) return s;
            var prior = s.DiscoverySchedules.FirstOrDefault(p => p.IntegrationId == source.Id && p.Provider == source.Provider);
            var trusted = DiscoveryRules.Options(s, source).Where(t => ids.Contains(t.Id)).ToArray();
            if (input.ExpectedRevision != prior?.Revision || trusted.Length != ids.Length)
            {
                result = Result.Failure(Changed, ErrorType.Conflict);
                return s;
            }

            // Reauthorising rotated credentials should retain decisions for the
            // same destination. Never transfer them to another scope or environment.
            var retain = prior is not null && DiscoveryRules.SameDestination(s, prior, source);
            var same = retain && prior!.ConnectionVersion == source.UpdatedAt;
            var previous = retain ? prior!.Findings.Select(f => f.Decision == DiscoveryDecision.Pending
                ? f with { Revision = Guid.NewGuid(), Consecutive = 0, RuleNote = f.ManualOnly ? f.RuleNote : null,
                    Current = same && f.Current && (input.IncludeInventory || f.Link is not null) } : f).ToArray() : [];
            saved = new(prior?.Id ?? Guid.NewGuid(), Guid.NewGuid(), source.Provider, source.Id, source.UpdatedAt,
                DiscoveryRules.Scope(s, source), DiscoveryRules.EnvironmentId(s, source), owner, input.IntervalMinutes,
                input.IncludeInventory, input.Paused, input.AutoAcceptAfter, trusted,
                input.IntervalMinutes > 0 && !input.Paused ? clock.GetUtcNow() : null, previous)
            {
                LastRun = same ? prior!.LastRun : null,
                LastComplete = same ? prior!.LastComplete : null
            };
            result = Result.Success();
            return prior is null ? s with { DiscoverySchedules = [.. s.DiscoverySchedules, saved] } : DiscoveryQueue.Replace(s, saved);
        }, ct);
        if (saved is not null)
            await Log(AuditAction.DiscoveryScheduleSaved, saved.Id, new { saved.Provider, saved.IntegrationId, saved.Revision,
                saved.IntervalMinutes, saved.Paused, saved.IncludeInventory, saved.AutoAcceptAfter, TrustedIds = ids }, ct);
        return result;
    }

    public async Task<Result> RemoveAsync(Guid id, Guid revision, Func<Snapshot, string, bool> can, CancellationToken ct)
    {
        var result = Result.Failure(Denied, ErrorType.Unauthorized);
        await store.UpdateAsync(s =>
        {
            var plan = s.DiscoverySchedules.FirstOrDefault(p => p.Id == id);
            if (plan is null || !DiscoveryAccess.Configure(new(plan.Provider, plan.IntegrationId, "", null, default),
                Operator(s, user.UserId, key => can(s, key)))) return s;
            if (plan.Revision != revision)
            {
                result = Result.Failure(Changed, ErrorType.Conflict);
                return s;
            }
            result = Result.Success();
            return s with { DiscoverySchedules = s.DiscoverySchedules.Where(p => p.Id != id).ToArray() };
        }, ct);
        if (result.IsSuccess) await Log(AuditAction.DiscoveryScheduleDeleted, id, new { revision }, ct);
        return result;
    }

    public async Task<Result> DecideAsync(Guid id, ReviewDecision decision, Func<Snapshot, string, bool> can, CancellationToken ct)
    {
        var result = Result.Failure(Denied, ErrorType.Unauthorized);
        await store.UpdateAsync(s =>
        {
            var plan = s.DiscoverySchedules.FirstOrDefault(p => p.Findings.Any(f => f.Id == id));
            var grants = Operator(s, user.UserId, key => can(s, key));
            if (plan is null || Source(s, plan) is not { } source || !DiscoveryAccess.Configure(source, grants)) return s;
            var row = plan.Findings.Single(f => f.Id == id);
            if (!DiscoveryAccess.Visible(plan, row, grants)) return s;
            if (row.Revision != decision.Revision || row.Decision != (decision.Dismiss ? DiscoveryDecision.Pending : DiscoveryDecision.Dismissed))
            {
                result = Result.Failure(Changed, ErrorType.Conflict);
                return s;
            }
            var next = row with {
                Decision = decision.Dismiss ? DiscoveryDecision.Dismissed : DiscoveryDecision.Pending,
                Revision = Guid.NewGuid(), Consecutive = 0, DecidedAt = decision.Dismiss ? clock.GetUtcNow() : null,
                ManualOnly = true, RuleNote = decision.Dismiss ? null : "Reopened for manual review."
            };
            result = Result.Success();
            return DiscoveryQueue.Replace(s, plan with { Findings = plan.Findings.Select(f => f.Id == id ? next : f).ToArray() });
        }, ct);
        if (result.IsSuccess) await Log(AuditAction.DiscoveryFindingReviewed, id, decision, ct);
        return result;
    }

    private Task Log(AuditAction action, Guid id, object details, CancellationToken ct) =>
        audit.LogAsync(AuditHelper.CreateLog(action, AuditArea.IntegrationReview, user.UserName, user.UserId, id, details), ct);
}
