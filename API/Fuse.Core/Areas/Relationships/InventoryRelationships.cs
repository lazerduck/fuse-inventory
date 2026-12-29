using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.Environment;
using Fuse.Core.Areas.ExternalResource;
using Fuse.Core.Areas.Identity;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Position;
using Fuse.Core.Areas.Responsibility;
using Fuse.Core.Areas.Risk;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.Relationships;

public enum ResourceType
{
    Application, Instance, DataStore, External, MessageBroker, Queue, Topic,
    Platform, Account, Identity, SecretProvider, Position, Risk, Integration, Review, Subscription
}

public enum RelationshipType
{
    InstanceOf, HostedOn, DependsOn, UsesChannel, ChannelOf, AuthenticatesAs, AccountFor,
    OwnsIdentity, AssignedTo, UsesVault, ConfiguredBy, ResponsibleFor, Affects, Inspects, Checks, ImportedFrom, SubscriptionOf, ConsumesVia,
    OwnsRisk, RiskApproverFor
}

// Keys are type-scoped. Existing graph deep links keep their appi-, ds-, mb- and ext- prefixes.
// No resource definition, connection string, secret name, credential or inspection payload is returned.
public sealed record RelationshipResource(string Key, ResourceType Kind, Guid Id, string Name,
    Guid? ParentId = null, Guid? EnvironmentId = null, string? EnvironmentName = null,
    string? Owner = null, string? Version = null, string? Description = null,
    string? Provider = null, string? Status = null, DateTimeOffset? CheckedAt = null);

public sealed record DiscoveryReference(Guid FindingId, bool Automatic);

public sealed record InventoryRelationship(string Source, string Target, RelationshipType Type,
    string? Detail = null, Guid? DependencyId = null, ApplicationInstanceDependency? Dependency = null,
    bool ResolvedFromApplication = false, DiscoveryReference? Discovery = null);

public sealed record RelationshipMap(IReadOnlyList<RelationshipResource> Resources,
    IReadOnlyList<InventoryRelationship> Links, IReadOnlyList<string> Warnings,
    IReadOnlyList<ResourceType> ReadableKinds);

/// <summary>
/// A read-only projection of ONE inventory snapshot for ONE caller. Do not cache across callers.
/// A missing permission excludes both endpoints' links, including reverse links and warnings.
/// </summary>
public sealed class InventoryRelationships
{
    private readonly Snapshot snapshot;
    private readonly Func<string, bool> can;
    private readonly Dictionary<string, RelationshipResource> nodes = [];
    private readonly List<InventoryRelationship> links = [];
    private readonly List<string> warnings = [];
    private readonly HashSet<ResourceType> readable = [];
    private readonly Dictionary<Guid, string> environments;
    private readonly Dictionary<Guid, Models.Application> applications;
    private readonly HashSet<Guid> duplicateInstances;
    private readonly Dictionary<(Guid Instance, Guid Record), DiscoveryFinding> decisions = [];

    private InventoryRelationships(Snapshot snapshot, Func<string, bool> can)
    {
        this.snapshot = snapshot;
        this.can = can;
        environments = can(EnvironmentPermissions.ReadKey) ? snapshot.Environments.ToDictionary(e => e.Id, e => e.Name) : [];
        applications = can(ApplicationPermissions.ReadKey) ? snapshot.Applications.ToDictionary(a => a.Id) : [];
        // Keep proposals out of the graph. Expose just a route to a retained
        // decision, and only to callers who can open the corresponding finding.
        if (applications.Count > 0 && can(IntegrationReviewPermissions.ImportKey) && can(IntegrationReviewPermissions.ReadKey))
        {
            var sources = ReviewSources.All(snapshot).Select(x => (x.Provider, x.Id)).ToHashSet();
            foreach (var plan in snapshot.DiscoverySchedules.Where(p => sources.Contains((p.Provider, p.IntegrationId))))
            foreach (var finding in plan.Findings)
            {
                if (finding.Decision is not (DiscoveryDecision.Accepted or DiscoveryDecision.AutoAccepted) ||
                    finding.Link is not { } link || !DiscoveryAccess.Visible(plan, finding, can)) continue;
                var record = finding.DependencyId ?? (plan.Provider == "keycloak" ? finding.Candidate.InventoryId : null);
                if (record.HasValue) decisions[(link.InstanceId, record.Value)] = finding;
            }
        }
        // Old snapshots can contain duplicate instance IDs. Never join two
        // deployments' credentials, dependencies or owners through one key.
        duplicateInstances = applications.Values.SelectMany(a => a.Instances).CountBy(i => i.Id)
            .Where(pair => pair.Value > 1).Select(pair => pair.Key).ToHashSet();
        foreach (var id in duplicateInstances)
            warnings.Add($"Instance {id} occurs more than once. Correct the duplicate ID to include its relationships.");
    }

    public static RelationshipMap Build(Snapshot snapshot, Func<string, bool> allows)
    {
        var model = new InventoryRelationships(snapshot, allows);
        model.Resources();
        model.Dependencies();
        model.Access();
        model.ResponsibilitiesAndRisks();
        model.Inspections();
        return new(model.nodes.Values.ToArray(), model.links, model.warnings, model.readable.ToArray());
    }

    private bool Allow(string permission, params ResourceType[] kinds)
    {
        if (!can(permission)) return false;
        readable.UnionWith(kinds);
        return true;
    }

    private void Link(string source, string target, RelationshipType type, string? detail = null, Guid? dependencyId = null,
        DiscoveryReference? discovery = null)
    {
        if (nodes.ContainsKey(source) && nodes.ContainsKey(target))
            links.Add(new(source, target, type, detail, dependencyId, Discovery: discovery));
    }

    // Subscribers in the persisted broker model are scoped, case-sensitive names.
    // Derive a stable, URL-safe identifier without inventing a second persisted list.
    private static Guid SubscriptionId(Guid broker, Guid topic, string name)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes($"{broker:N}/{topic:N}/{name}");
        return new Guid(System.Security.Cryptography.SHA256.HashData(bytes).AsSpan(0, 16));
    }

    private void Resources()
    {
        if (Allow(PlatformPermissions.ReadKey, ResourceType.Platform))
            foreach (var p in snapshot.Platforms)
                nodes[$"platform-{p.Id}"] = new($"platform-{p.Id}", ResourceType.Platform, p.Id, p.DisplayName);
        if (Allow(SecretProviderPermissions.ReadKey, ResourceType.SecretProvider))
            foreach (var p in snapshot.SecretProviders)
                nodes[$"vault-{p.Id}"] = new($"vault-{p.Id}", ResourceType.SecretProvider, p.Id, p.Name);
        if (Allow(AccountPermissions.ReadKey, ResourceType.Account))
            foreach (var a in snapshot.Accounts)
                nodes[$"account-{a.Id}"] = new($"account-{a.Id}", ResourceType.Account, a.Id,
                    a.UserName ?? a.Parameters?.GetValueOrDefault("keycloakClientId") ?? $"{a.AuthKind} · {a.Id.ToString()[..8]}");
        if (Allow(IdentityPermissions.ReadKey, ResourceType.Identity))
            foreach (var i in snapshot.Identities)
                nodes[$"identity-{i.Id}"] = new($"identity-{i.Id}", ResourceType.Identity, i.Id, i.Name);
        if (Allow(ExternalResourcePermissions.ReadKey, ResourceType.External))
            foreach (var e in snapshot.ExternalResources)
                nodes[$"ext-{e.Id}"] = new($"ext-{e.Id}", ResourceType.External, e.Id, e.Name, Description: e.Description);
        if (Allow(DataStorePermissions.ReadKey, ResourceType.DataStore))
            foreach (var d in snapshot.DataStores)
            {
                var key = $"ds-{d.Id}";
                nodes[key] = new(key, ResourceType.DataStore, d.Id, d.Name, EnvironmentId: EnvironmentId(d.EnvironmentId),
                    EnvironmentName: environments.GetValueOrDefault(d.EnvironmentId), Description: d.Description);
                if (d.PlatformId.HasValue) Link(key, $"platform-{d.PlatformId}", RelationshipType.HostedOn);
            }
        if (Allow(MessageBrokerPermissions.ReadKey, ResourceType.MessageBroker, ResourceType.Queue, ResourceType.Topic, ResourceType.Subscription))
            foreach (var b in snapshot.MessageBrokers)
            {
                var key = $"mb-{b.Id}";
                nodes[key] = new(key, ResourceType.MessageBroker, b.Id, b.Name, EnvironmentId: EnvironmentId(b.EnvironmentId),
                    EnvironmentName: environments.GetValueOrDefault(b.EnvironmentId), Description: b.Description);
                void Channel(Guid id, string name, ResourceType kind)
                {
                    var channel = $"channel-{b.Id}-{id}";
                    nodes[channel] = new(channel, kind, id, name, b.Id, EnvironmentId(b.EnvironmentId), environments.GetValueOrDefault(b.EnvironmentId));
                    Link(channel, key, RelationshipType.ChannelOf);
                }
                foreach (var queue in b.Queues ?? []) Channel(queue.Id, queue.Name, ResourceType.Queue);
                foreach (var topic in b.Topics ?? [])
                {
                    Channel(topic.Id, topic.Name, ResourceType.Topic);
                    foreach (var name in (topic.Subscribers ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal))
                    {
                        var id = SubscriptionId(b.Id, topic.Id, name);
                        var subscription = $"subscription-{id}";
                        nodes[subscription] = new(subscription, ResourceType.Subscription, id, name, b.Id,
                            EnvironmentId(b.EnvironmentId), environments.GetValueOrDefault(b.EnvironmentId));
                        Link(subscription, $"channel-{b.Id}-{topic.Id}", RelationshipType.SubscriptionOf);
                    }
                }
            }

        if (!Allow(ApplicationPermissions.ReadKey, ResourceType.Application, ResourceType.Instance)) return;
        foreach (var app in applications.Values)
        {
            var key = $"app-{app.Id}";
            nodes[key] = new(key, ResourceType.Application, app.Id, app.Name, Owner: app.Owner, Version: app.Version, Description: app.Description);
            foreach (var i in app.Instances)
            {
                if (duplicateInstances.Contains(i.Id)) continue;
                var instance = $"appi-{i.Id}";
                nodes[instance] = new(instance, ResourceType.Instance, i.Id, app.Name, app.Id, EnvironmentId(i.EnvironmentId),
                    environments.GetValueOrDefault(i.EnvironmentId), app.Owner, i.Version ?? app.Version, app.Description);
                Link(instance, key, RelationshipType.InstanceOf);
                if (i.PlatformId.HasValue)
                {
                    var evidence = i.DockerEvidence is { Count: > 0 }
                        ? $"Confirmed from Docker · {i.DockerEvidence.Max(e => e.ConfirmedAt):yyyy-MM-dd}" : null;
                    Link(instance, $"platform-{i.PlatformId}", RelationshipType.HostedOn, evidence);
                }
                if (i.AppConfigurationProviderId.HasValue) Link(instance, $"vault-{i.AppConfigurationProviderId}", RelationshipType.ConfiguredBy);
                if (i.ApiKey is { Kind: SecretBindingKind.AzureKeyVault, AzureKeyVault: {} binding } && can(ApplicationPermissions.ReadInstanceAPIKey))
                    Link(instance, $"vault-{binding.ProviderId}", RelationshipType.UsesVault);
            }
        }
    }

    private Guid? EnvironmentId(Guid id) => environments.ContainsKey(id) ? id : null;

    private string? Target(TargetKind kind, Guid id) => kind switch
    {
        TargetKind.Application when duplicateInstances.Contains(id) => null,
        TargetKind.Application => nodes.ContainsKey($"appi-{id}") ? $"appi-{id}" : $"app-{id}",
        TargetKind.DataStore when readable.Contains(ResourceType.DataStore) => $"ds-{id}",
        TargetKind.MessageBroker when readable.Contains(ResourceType.MessageBroker) => $"mb-{id}",
        TargetKind.External when readable.Contains(ResourceType.External) => $"ext-{id}",
        _ => null
    };

    private void Dependencies()
    {
        foreach (var app in applications.Values)
        foreach (var instance in app.Instances)
        foreach (var d in instance.Dependencies)
        {
            if (duplicateInstances.Contains(instance.Id)) continue;
            var source = $"appi-{instance.Id}";
            var target = Target(d.TargetKind, d.TargetId);
            if (target is null) continue;
            var legacy = d.TargetKind == TargetKind.Application && target == $"app-{d.TargetId}";
            if (legacy && applications.TryGetValue(d.TargetId, out var other))
            {
                var matches = other.Instances.Where(i => i.EnvironmentId == instance.EnvironmentId).Take(2).ToArray();
                if (matches.Length != 1)
                {
                    var reason = matches.Length == 0 ? "no instance" : "multiple matching instances";
                    warnings.Add($"{app.Name}: dependency on {other.Name} has {reason} in the same environment and was omitted.");
                    continue;
                }
                target = $"appi-{matches[0].Id}";
            }
            if (!nodes.ContainsKey(target))
            {
                warnings.Add($"{app.Name}: a dependency target is missing and was omitted.");
                continue;
            }
            var safe = d with
            {
                AccountId = d.AuthKind == DependencyAuthKind.Account && nodes.ContainsKey($"account-{d.AccountId}") ? d.AccountId : null,
                IdentityId = d.AuthKind == DependencyAuthKind.Identity && nodes.ContainsKey($"identity-{d.IdentityId}") ? d.IdentityId : null
            };
            DiscoveryReference? decision = null;
            if (d.DiscoveryConfirmedAt.HasValue && decisions.TryGetValue((instance.Id, d.Id), out var finding) &&
                finding.DependencyId == d.Id && finding.Candidate.InventoryId == (safe.ChannelId ?? safe.AccountId))
                decision = new(finding.Id, finding.Decision == DiscoveryDecision.AutoAccepted);
            links.Add(new(source, target, RelationshipType.DependsOn, d.Purpose, d.Id, safe, legacy, decision));
            if (d.ChannelId is Guid id && d.TargetKind == TargetKind.MessageBroker)
            {
                var channel = $"channel-{d.TargetId}-{id}";
                if (!nodes.ContainsKey(channel)) warnings.Add($"{app.Name}: the linked queue or topic is missing.");
                Link(source, channel, RelationshipType.UsesChannel, d.Subscription, d.Id);
                if (d.Subscription is { } name && d.Interaction == DependencyInteraction.Consumes)
                {
                    var subscription = $"subscription-{SubscriptionId(d.TargetId, id, name)}";
                    if (!nodes.ContainsKey(subscription)) warnings.Add($"{app.Name}: the linked subscription is missing.");
                    Link(source, subscription, RelationshipType.ConsumesVia, dependencyId: d.Id);
                }
            }
            if (safe.AccountId.HasValue) Link(source, $"account-{safe.AccountId}", RelationshipType.AuthenticatesAs, nodes[target].Name, d.Id);
            if (safe.IdentityId.HasValue) Link(source, $"identity-{safe.IdentityId}", RelationshipType.AuthenticatesAs, nodes[target].Name, d.Id);
        }
    }

    private void Access()
    {
        if (readable.Contains(ResourceType.Account))
            foreach (var account in snapshot.Accounts)
            {
                var key = $"account-{account.Id}";
                if (Target(account.TargetKind, account.TargetId) is {} target)
                {
                    DiscoveryReference? decision = null;
                    if (account.TargetKind == TargetKind.Application && account.ImportedFrom?.Provider == "keycloak" &&
                        decisions.TryGetValue((account.TargetId, account.Id), out var finding) && finding.DependencyId is null
                        && finding.Candidate.Item.Name == account.ImportedFrom.ExternalName &&
                        finding.Candidate.Item.Scope == account.ImportedFrom.Scope &&
                        finding.Candidate.Item.NativeId == account.ImportedFrom.NativeId)
                        decision = new(finding.Id, false);
                    Link(key, target, RelationshipType.AccountFor, discovery: decision);
                }
                if (account.SecretBinding is { Kind: SecretBindingKind.AzureKeyVault, AzureKeyVault: {} binding })
                    Link(key, $"vault-{binding.ProviderId}", RelationshipType.UsesVault);
            }
        if (readable.Contains(ResourceType.Identity))
            foreach (var identity in snapshot.Identities)
            {
                var key = $"identity-{identity.Id}";
                if (identity.OwnerInstanceId.HasValue) Link($"appi-{identity.OwnerInstanceId}", key, RelationshipType.OwnsIdentity);
                foreach (var a in identity.Assignments)
                    if (Target(a.TargetKind, a.TargetId) is {} target)
                        Link(key, target, RelationshipType.AssignedTo, a.Role);
            }
    }

    private void ResponsibilitiesAndRisks()
    {
        if (Allow(PositionPermissions.ReadKey, ResourceType.Position))
        {
            foreach (var p in snapshot.Positions)
                nodes[$"position-{p.Id}"] = new($"position-{p.Id}", ResourceType.Position, p.Id, p.Name);
            if (can(ResponsibilityPermissions.ReadKey))
            {
                var roles = snapshot.ResponsibilityTypes.ToDictionary(t => t.Id, t => t.Name);
                foreach (var a in snapshot.ResponsibilityAssignments)
                {
                    if (!applications.TryGetValue(a.ApplicationId, out var app)) continue;
                    var role = roles.GetValueOrDefault(a.ResponsibilityTypeId);
                    if (a.Scope == ResponsibilityScope.All)
                        Link($"position-{a.PositionId}", $"app-{a.ApplicationId}", RelationshipType.ResponsibleFor, role);
                    foreach (var i in app.Instances.Where(i => a.Scope == ResponsibilityScope.All || i.EnvironmentId == a.EnvironmentId))
                        Link($"position-{a.PositionId}", $"appi-{i.Id}", RelationshipType.ResponsibleFor, role);
                }
            }
        }
        if (!Allow(RiskPermissions.ReadKey, ResourceType.Risk)) return;
        var dependencies = links.Where(l => l.Type == RelationshipType.DependsOn).ToLookup(l => l.DependencyId);
        foreach (var risk in snapshot.Risks)
        {
            var key = $"risk-{risk.Id}";
            nodes[key] = new(key, ResourceType.Risk, risk.Id, risk.Title, Status: risk.Status.ToString());
            Link($"position-{risk.OwnerPositionId}", key, RelationshipType.OwnsRisk);
            if (risk.ApproverPositionId is Guid approver)
                Link($"position-{approver}", key, RelationshipType.RiskApproverFor);
            var target = risk.TargetType switch
            {
                "Application" => $"app-{risk.TargetId}",
                "ApplicationInstance" => $"appi-{risk.TargetId}",
                "Account" => $"account-{risk.TargetId}",
                "ExternalResource" => $"ext-{risk.TargetId}",
                "DataStore" => $"ds-{risk.TargetId}",
                _ => null
            };
            if (target is not null) Link(key, target, RelationshipType.Affects, risk.Impact.ToString());
            if (risk.TargetType == "Dependency")
                foreach (var dep in dependencies[risk.TargetId])
                    Link(key, dep.Source, RelationshipType.Affects, risk.Impact.ToString(), dep.DependencyId);
        }
    }

    private void Inspections()
    {
        var sources = ReviewSources.All(snapshot).Where(s => can(s.Provider + "integrations:read"));
        foreach (var s in sources)
        {
            readable.Add(ResourceType.Integration);
            var key = $"integration-{s.Provider}-{s.Id}";
            nodes[key] = new(key, ResourceType.Integration, s.Id, s.Name, Provider: s.Provider);
            if (s.TargetId is Guid id)
                Link(key, s.Provider is "rabbitmq" or "servicebus" ? $"mb-{id}" : $"ds-{id}", RelationshipType.Inspects);
        }
        // Provenance is a historical link, not a live dependency. Only return it
        // when the caller can see both the inventory item and the source.
        void Origin(string item, InventoryOrigin? origin)
        {
            if (origin is not null)
            {
                var detail = origin.RecordedAt is DateTime at ? $"Recorded {at:yyyy-MM-dd}" : null;
                if (origin.Coverage == "limited") detail = detail is null ? "Limited visibility" : $"{detail} · Limited visibility";
                Link(item, $"integration-{origin.Provider}-{origin.IntegrationId}", RelationshipType.ImportedFrom, detail);
            }
        }
        if (readable.Contains(ResourceType.Account))
            foreach (var account in snapshot.Accounts) Origin($"account-{account.Id}", account.ImportedFrom);
        if (readable.Contains(ResourceType.MessageBroker))
            foreach (var broker in snapshot.MessageBrokers)
                foreach (var queue in broker.Queues ?? []) Origin($"channel-{broker.Id}-{queue.Id}", queue.ImportedFrom);

        foreach (var review in snapshot.IntegrationReviews)
        {
            if (!ReviewView.CanRead(review.Input, can)) continue;
            readable.Add(ResourceType.Review);
            var key = $"review-{review.Id}";
            var source = $"integration-{review.Input.Provider}-{review.Input.IntegrationId}";
            nodes.TryGetValue(source, out var connection);
            // Keep the time of the last observation, but never present a match for a previous scope as current.
            var status = review.LastAttempt is null ? "Pending"
                : connection is null || review.ScopeFingerprint != ReviewSources.Scope(snapshot, review.Input)
                    ? "Needs review" : review.LastAttempt.Evidence.Status.ToString();
            nodes[key] = new(key, ResourceType.Review, review.Id, review.Name, Provider: review.Input.Provider,
                Status: status, CheckedAt: review.LastAttempt?.CheckedAt);
            Link(key, source, RelationshipType.Checks);
            var via = connection is null ? null : $"Via connection · {connection.Name}";
            if (review.Input.AccountId is Guid account && nodes.TryGetValue($"account-{account}", out var login))
            {
                Link(key, login.Key, RelationshipType.Checks);
                via = $"Via account · {login.Name}";
            }
            if (Guid.TryParse(review.Input.Fields.GetValueOrDefault("identityId"), out var identity) &&
                nodes.TryGetValue($"identity-{identity}", out var principal))
            {
                Link(key, principal.Key, RelationshipType.Checks);
                via = $"Via identity · {principal.Name}";
            }

            // Match the review list and MCP findings, including checks linked through
            // credentials. Resolve each application once even when also linked explicitly.
            if (applications.Count == 0) continue;
            foreach (var app in ReviewSources.Applications(snapshot, review))
                Link(key, $"appi-{app.InstanceId}", RelationshipType.Checks,
                    review.ApplicationInstanceIds.Contains(app.InstanceId) ? null : via);
        }
    }
}
