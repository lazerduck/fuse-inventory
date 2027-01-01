using Fuse.Core.Areas.Application;
using Fuse.Core.Helpers;
using Fuse.Core.Models;
using Microsoft.Extensions.Logging;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed partial class DiscoveryScheduleService
{
    public Task<Result> RunNowAsync(Guid id, Guid revision, Func<Snapshot, string, bool> can, CancellationToken ct) =>
        RunAsync(id, revision, can, ct);

    public Task<Result> RunDueAsync(Guid id, Guid revision, CancellationToken ct) =>
        RunAsync(id, revision, null, ct);

    private async Task<Result> RunAsync(Guid id, Guid revision, Func<Snapshot, string, bool>? request, CancellationToken ct)
    {
        var scheduled = request is null;
        var runId = Guid.NewGuid();
        ReviewSource? source = null;
        DiscoverySchedule? lease = null;
        var result = Result.Failure(Changed, ErrorType.Conflict);

        // Claim a due slot under the inventory lock. A replacement configuration
        // cancels the lease. No connection I/O happens while the store is locked.
        await store.UpdateAsync(s =>
        {
            var now = clock.GetUtcNow();
            var plan = s.DiscoverySchedules.FirstOrDefault(p => p.Id == id);
            if (plan is null || plan.Revision != revision) return s;
            source = Source(s, plan);
            if (request is not null && (source is null || !DiscoveryAccess.Configure(source,
                Operator(s, user.UserId, key => request(s, key)))))
            {
                result = Result.Failure(Denied, ErrorType.Unauthorized);
                return s;
            }
            if (plan.Running(now) || scheduled && !plan.Due(now))
            {
                result = Result.Failure("This scan is in progress or no longer due.", ErrorType.Conflict);
                return s;
            }
            if (DiscoveryRules.Blocked(s, plan, source) is { } reason)
            {
                result = Result.Failure(reason, ErrorType.Conflict);
                return DiscoveryQueue.Replace(s, plan with { Suspension = reason, NextRun = null });
            }
            // A process can stop after claiming a slot. Do not count evidence
            // across an abandoned attempt or a whole missed interval.
            var interrupted = plan.RunId.HasValue ||
                plan.NextRun is { } due && now >= due.AddMinutes(plan.IntervalMinutes);
            lease = plan with {
                RunId = runId, LeaseUntil = now.AddMinutes(4),
                NextRun = scheduled ? now.AddMinutes(plan.IntervalMinutes) : plan.NextRun,
                Findings = !interrupted ? plan.Findings : plan.Findings.Select(f =>
                    f.Decision == DiscoveryDecision.Pending && f.Consecutive > 0
                        ? f with { Consecutive = 0, Revision = Guid.NewGuid() } : f).ToArray()
            };
            return DiscoveryQueue.Replace(s, lease);
        }, ct);
        if (lease is null || source is null) return result;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var token = deadline.Token;
        DiscoverySchedule? finished = null;
        try
        {
            var access = DiscoveryAccess.Grants(await store.GetAsync(token), lease.OwnerId);
            var comparison = await imports.CompareAsync(source, (_, item) => DiscoveryAccess.Read(item, access),
                token, _ => access(ApplicationPermissions.ReadKey));
            if (comparison.Value is { } report)
            {
                await Publish(report);
                if (scheduled && finished is { AutoAcceptAfter: > 0 })
                    await AcceptMatches(finished, token);
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            // Provider exceptions can include connection details.
            logger.LogWarning("Discovery {Schedule} stopped with {ErrorType}", id, e.GetType().Name);
        }
        finally
        {
            if (finished is null) await Publish(new(clock.GetUtcNow(), "unavailable", []));
            await store.UpdateAsync(s => Active(s) is { } plan
                ? DiscoveryQueue.Replace(s, plan with { RunId = null, LeaseUntil = null }) : s, CancellationToken.None);
        }
        return finished is null ? result : Result.Success();

        DiscoverySchedule? Active(Snapshot s) =>
            s.DiscoverySchedules.FirstOrDefault(p => p.Id == id && p.Revision == revision && p.RunId == runId);

        async Task Publish(DiscoveryReport report)
        {
            await store.UpdateAsync(s =>
            {
                var now = clock.GetUtcNow();
                var plan = Active(s);
                if (plan is null || !plan.Running(now)) return s;
                if (DiscoveryRules.Blocked(s, plan, Source(s, plan)) is { } reason)
                {
                    result = Result.Failure(reason, ErrorType.Conflict);
                    return DiscoveryQueue.Replace(s, plan with { Suspension = reason, NextRun = null });
                }
                var updated = DiscoveryQueue.Reconcile(s, plan, report, now, scheduled);
                if (!ReferenceEquals(plan.Findings, lease.Findings))
                {
                    // A human can finish a review while the provider is responding.
                    // Never let the older response overwrite that newer decision.
                    var start = lease.Findings.ToDictionary(f => f.Id, f => f.Revision);
                    var changed = plan.Findings.Where(f => start.GetValueOrDefault(f.Id) != f.Revision)
                        .ToDictionary(f => f.Id);
                    updated = updated with { Findings = [.. changed.Values, .. updated.Findings.Where(f => !changed.ContainsKey(f.Id))] };
                }
                finished = updated;
                return DiscoveryQueue.Replace(s, updated);
            }, CancellationToken.None);
        }
    }

    private async Task AcceptMatches(DiscoverySchedule plan, CancellationToken ct)
    {
        foreach (var row in plan.Findings.Where(f => f.Decision == DiscoveryDecision.Pending && f.Current &&
            f.Link is not null && f.Consecutive >= plan.AutoAcceptAfter && f.RuleNote is null).Take(8))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if ((await imports.AutoAcceptAsync(plan, row, clock, ct)).IsSuccess) continue;
            }
            catch (Exception e)
            {
                logger.LogWarning("Automatic verification for {Finding} stopped with {ErrorType}", row.Id, e.GetType().Name);
            }
            // A failed re-read needs a new series of qualifying scans, including
            // when a timeout cancelled the original provider call.
            await store.UpdateAsync(s =>
            {
                var current = s.DiscoverySchedules.FirstOrDefault(p => p.Id == plan.Id && p.RunId == plan.RunId);
                if (current is null) return s;
                return DiscoveryQueue.Replace(s, current with {
                    Findings = current.Findings.Select(f => f.Id == row.Id && f.Revision == row.Revision
                        ? f with { Revision = Guid.NewGuid(), Consecutive = 0, RuleNote = "Live verification changed. Review manually." }
                        : f).ToArray()
                });
            }, CancellationToken.None);
            ct.ThrowIfCancellationRequested();
        }
    }
}
