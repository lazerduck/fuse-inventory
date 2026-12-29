namespace Fuse.Core.Areas.IntegrationReviews;

public enum DiscoveryDecision { Pending, Dismissed, Accepted, AutoAccepted, Resolved }

public sealed record DiscoveryFinding(Guid Id, Guid Revision, DiscoveryCandidate Candidate, ApplicationLink? Link,
    DiscoveryDecision Decision, bool Current, DateTimeOffset FirstSeen, DateTimeOffset LastSeen, int Sightings,
    int Consecutive, string? RuleNote = null, DateTimeOffset? DecidedAt = null, bool ManualOnly = false, Guid? DependencyId = null);

public sealed record TrustedInventory(Guid Id, string Name, string Scope, DateTime? RecordedAt);

public sealed record SaveDiscoverySchedule(string Provider, Guid IntegrationId, int IntervalMinutes,
    bool IncludeInventory, bool Paused = false, int AutoAcceptAfter = 0, Guid[]? TrustedIds = null,
    Guid? ExpectedRevision = null);
public sealed record ReviewDecision(Guid Revision, bool Dismiss);

public sealed record DiscoveryRun(DateTimeOffset CheckedAt, bool Scheduled, string Coverage,
    string? ActivityCoverage, bool Truncated);

public sealed record DiscoverySchedule(Guid Id, Guid Revision, string Provider, Guid IntegrationId,
    DateTime ConnectionVersion, string Scope, Guid? EnvironmentId, Guid OwnerId, int IntervalMinutes,
    bool IncludeInventory, bool Paused, int AutoAcceptAfter, IReadOnlyList<TrustedInventory> Trusted,
    DateTimeOffset? NextRun, IReadOnlyList<DiscoveryFinding> Findings)
{
    public Guid? RunId { get; init; }
    public DateTimeOffset? LeaseUntil { get; init; }
    public DiscoveryRun? LastRun { get; init; }
    public DateTimeOffset? LastComplete { get; init; }
    public string? Suspension { get; init; }

    public bool Running(DateTimeOffset now) => RunId.HasValue && LeaseUntil > now;
    public bool Due(DateTimeOffset now) => !Paused && Suspension is null && IntervalMinutes >= 15 &&
        NextRun <= now && !Running(now);
}

// Keep the owner, scope fingerprint and worker lease off the wire. Visibility is
// checked on each finding, including mixed broker queue and account listings.
public sealed record DiscoveryScheduleView(Guid Id, Guid Revision, int IntervalMinutes, bool IncludeInventory,
    bool Paused, int AutoAcceptAfter, Guid[] TrustedIds, DateTimeOffset? NextRun, DiscoveryRun? LastRun,
    DateTimeOffset? LastComplete, bool Running, string? Suspension);

public sealed record DiscoveryConnection(ReviewSource Source, bool CanConfigure, bool CanAutomate,
    bool CanDecide, IReadOnlyList<TrustedInventory> Options, DiscoveryScheduleView? Schedule,
    IReadOnlyList<DiscoveryFinding> Findings, bool Removed = false);
