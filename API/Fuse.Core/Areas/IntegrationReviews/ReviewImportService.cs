using Fuse.Core.Areas.Audit;
using Fuse.Core.Areas.KeycloakIntegration;
using Fuse.Core.Areas.MongoDbIntegration;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.RedisIntegration;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

public sealed record ObservedItem(string Kind, string Name, string Scope, string Coverage = "observed", string? NativeId = null);
public sealed record ImportSelection(string Provider, Guid IntegrationId, ObservedItem Item, Guid? InstanceId = null,
    DependencyInteraction Interaction = DependencyInteraction.DependsOn, bool RequireEvidence = false,
    Guid? FindingId = null, Guid? FindingRevision = null);
public sealed record ImportPreview(ImportSelection Selection, DateTime ConnectionVersion, Guid? ExistingId, string Destination, bool LinkDependency,
    Guid DestinationId, string ResourceFingerprint, bool RecordOrigin, string? Application, Guid? ApplicationId, Guid? EnvironmentId, string? ConfirmationToken = null);
public sealed record ImportReceipt(Guid InventoryId, bool Created, bool Linked);

public sealed partial class ReviewImportService(IFuseStore store, IAuditService audit, ICurrentUser user,
    IPostgreSqlIntegrationService postgres, IRedisIntegrationService redis, IMongoDbIntegrationService mongo,
    IRabbitMqIntegrationService rabbit, IKeycloakIntegrationService keycloak, IServiceBusIntegrationService bus,
    IClientActivityReader? activityReader = null)
{
    public async Task<IReadOnlyList<ObservedItem>> DiscoverAsync(string provider, Guid id, CancellationToken ct) =>
        (await ObserveAsync(provider, id, ct)).Items;

    private sealed record Observation(IReadOnlyList<ObservedItem> Items, string Coverage, DateTimeOffset CheckedAt,
        Func<ObservedItem, bool>? CompleteScope = null)
    {
        public bool CanEstablishAbsence(ObservedItem item) => Coverage == "complete" || CompleteScope?.Invoke(item) == true;
    }

    // Preserve the difference between a successful empty list and a failed inspection,
    // even for providers that report failures in a successful transport response.
    private async Task<Observation> ObserveAsync(string provider, Guid id, CancellationToken ct)
    {
        static Observation Read(DateTimeOffset at, string status, IEnumerable<ObservedItem> rows,
            Func<ObservedItem, bool>? completeScope = null)
        {
            var items = rows.Distinct().OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.Ordinal)
                .ThenBy(i => i.Scope, StringComparer.Ordinal).ToArray();
            var coverage = status switch
            {
                "complete" or "visible" => "complete",
                "limited" or "partial" or "limit-reached" or "truncated" => "limited",
                _ when items.Length > 0 => "limited",
                "denied" or "permission-denied" => "denied",
                _ => "unavailable"
            };
            return new(items, coverage, at, completeScope);
        }

        switch (provider)
        {
            case "postgresql" when (await postgres.DiscoverAsync(id, ct)).Value is {} pg:
                return Read(pg.ObservedAt, pg.ConnectionStatus == "connected" ? pg.RolesStatus : "unavailable",
                    pg.Roles.Where(r => r.CanLogin).Select(r => new ObservedItem("account", r.Name, "cluster", Coverage(pg.RolesStatus))));
            case "redis" when (await redis.DiscoverAsync(id, ct)).Value is {} cache:
                var acl = !cache.AclComplete && cache.AclStatus == "complete" ? "limited" : cache.AclStatus;
                return Read(cache.ObservedAt, cache.ConnectionStatus == "connected" ? acl : "unavailable",
                    cache.Users.Select(r => new ObservedItem("account", r.Username, "server", Coverage(acl))));
            case "mongodb" when (await mongo.DiscoverAsync(id, ct)).Value is {} db:
                var scopes = db.UserScopes.ToDictionary(u => u.AuthenticationDatabase, u => u.Status, StringComparer.Ordinal);
                var mongoCoverage = db.ConnectionStatus != "authenticated" || scopes.Count == 0 ? "unavailable"
                    : scopes.Values.All(status => status == "complete") ? "complete"
                    : scopes.Values.All(status => status == "denied") ? "denied" : "limited";
                return Read(db.ObservedAt, mongoCoverage,
                    db.Users.Select(r => new ObservedItem("account", r.Username, r.AuthenticationDatabase,
                        Coverage(scopes.GetValueOrDefault(r.AuthenticationDatabase)))),
                    item => db.ConnectionStatus == "authenticated" && scopes.GetValueOrDefault(item.Scope) == "complete");
            case "servicebus" when (await bus.DiscoverAsync(id, ct)).Value is {} serviceBus:
                return Read(serviceBus.ObservedAt, serviceBus.QueueVisibility,
                    serviceBus.Queues.Select(q => new ObservedItem("queue", q.Name, "namespace", Coverage(serviceBus.QueueVisibility))));
            case "rabbitmq" when (await rabbit.DiscoverAsync(id, ct)).Value is {} mq:
                var scope = (mq.TopologyStatus, mq.UsersStatus) switch
                {
                    ("complete", "complete") => "complete",
                    ("denied", "denied") => "denied",
                    ("complete" or "partial", _) or (_, "complete" or "partial") => "limited",
                    _ => "unavailable"
                };
                return Read(mq.ObservedAt, mq.ConnectionStatus == "connected" ? scope : "unavailable", RabbitItems(mq),
                    item => mq.ConnectionStatus == "connected" &&
                        (item.Kind == "queue" ? mq.TopologyStatus : mq.UsersStatus) == "complete");
            case "keycloak" when (await keycloak.DiscoverAsync(id, ct)).Value is {} kc:
                return Read(kc.ObservedAt, kc.ConnectionStatus == "authenticated" ? kc.ClientsStatus : "unavailable", ClientItems(kc));
            default:
                return new([], "unavailable", DateTimeOffset.UtcNow);
        }
    }

    private static string Coverage(string? status) => status is "complete" or "visible" ? "complete" : "limited";
    private static IEnumerable<ObservedItem> RabbitItems(Responses.RabbitMqDiscoveryResponse? d) =>
        d is null ? [] : d.Users.Select(u => new ObservedItem("account", u, "broker", Coverage(d.UsersStatus)))
            .Concat(d.Resources.Where(q => q.Kind == "queues").Select(q => new ObservedItem("queue", q.Name, d.VirtualHost, Coverage(d.TopologyStatus))));
    private static IEnumerable<ObservedItem> ClientItems(Responses.KeycloakDiscoveryResponse? d) =>
        d is null ? [] : d.Clients.Select(r => new ObservedItem("client", r.ClientId, d.Issuer.AbsoluteUri.TrimEnd('/'), Coverage(d.ClientsStatus), r.Id));

    private static ReviewSource? Source(Snapshot s, ImportSelection selection) =>
        ReviewSources.All(s).FirstOrDefault(x => x.Provider == selection.Provider && x.Id == selection.IntegrationId);

    public async Task<Result<ImportPreview>> PreviewAsync(ImportSelection selection, CancellationToken ct) =>
        (await CheckAsync(selection, ct)).Preview;

    // Keep the live signals on the server, including for the second check under
    // the inventory lock. A client-supplied name never authorises a change.
    private async Task<(Result<ImportPreview> Preview, ClientActivity? Activity)> CheckAsync(ImportSelection selection, CancellationToken ct, bool automatic = false)
    {
        if (selection.Item is null || string.IsNullOrWhiteSpace(selection.Item.Name))
            return (Result<ImportPreview>.Failure("Select an observed item."), null);
        var before = await store.GetAsync(ct);
        var source = Source(before, selection);
        if (source is null) return (Result<ImportPreview>.Failure("Connection not found.", ErrorType.NotFound), null);
        if (!DiscoveryQueue.Current(before, source, selection))
            return (Result<ImportPreview>.Failure("This finding changed. Refresh the review queue.", ErrorType.Conflict), null);
        var observation = await ObserveAsync(selection.Provider, selection.IntegrationId, ct);
        if (automatic && observation.Coverage != "complete") return (MissingEvidence(), null);
        var matches = observation.Items.Where(i => i.Kind == selection.Item.Kind && i.Name == selection.Item.Name && i.Scope == selection.Item.Scope)
            .Take(2).ToArray();
        if (matches.Length != 1 || selection.Item.NativeId is not null && matches[0].NativeId != selection.Item.NativeId)
            return (Result<ImportPreview>.Failure("The selected item is no longer visible. Inspect again.", ErrorType.Conflict), null);

        var observed = matches[0];
        ClientActivity? activity = null;
        if (selection.RequireEvidence)
        {
            if (!selection.InstanceId.HasValue || selection.Interaction != (selection.Provider == "rabbitmq"
                ? DependencyInteraction.Consumes : DependencyInteraction.DependsOn))
                return (MissingEvidence(), null);
            activity = await ActivityAsync(before, source, [observed], ct);
        }
        var s = await store.GetAsync(ct);
        if (Source(s, selection) != source)
            return (Result<ImportPreview>.Failure("The connection changed during discovery.", ErrorType.Conflict), null);
        return (Prepare(s, selection with { Item = observed }, source, activity), activity);
    }

    private static Result<ImportPreview> MissingEvidence() =>
        Result<ImportPreview>.Failure("The evidence no longer identifies this link. Inspect again before saving.", ErrorType.Conflict);

    private static Result<ImportPreview> Prepare(Snapshot s, ImportSelection selection, ReviewSource source, ClientActivity? activity = null)
    {
        if (!DiscoveryQueue.Current(s, source, selection))
            return Result<ImportPreview>.Failure("This finding changed. Refresh the review queue.", ErrorType.Conflict);
        var item = selection.Item;
        Models.Application? application = null;
        ApplicationInstance? instance = null;
        if (selection.InstanceId is Guid instanceId)
        {
            var matches = s.Applications.SelectMany(app => app.Instances.Where(i => i.Id == instanceId)
                .Select(i => (App: app, Instance: i))).Take(2).ToArray();
            if (matches.Length > 1)
                return Result<ImportPreview>.Failure("This instance ID is ambiguous. Resolve the duplicates before importing.", ErrorType.Conflict);
            if (matches.Length == 1) (application, instance) = matches[0];
        }
        if (instance is null && (selection.InstanceId.HasValue || item.Kind == "client"))
            return Result<ImportPreview>.Failure("Select an existing application instance.");
        if (selection.Interaction != DependencyInteraction.DependsOn && (instance is null || item.Kind != "queue" ||
            selection.Interaction is not (DependencyInteraction.Publishes or DependencyInteraction.Consumes)))
            return Result<ImportPreview>.Failure("Only a queue linked to an instance can have a messaging direction.");
        var target = item.Kind == "client" ? instance?.Id : source.TargetId;
        if (target is null) return Result<ImportPreview>.Failure("No inventory target is available.");
        if (item.Kind == "queue" && s.MessageBrokers.All(b => b.Id != target))
            return Result<ImportPreview>.Failure("Message broker no longer exists.", ErrorType.Conflict);
        var existing = Existing(s, selection, target.Value);
        if (existing.Length > 1) return Result<ImportPreview>.Failure("Several inventory records match this identity. Resolve the duplicates before importing.", ErrorType.Conflict);
        var origin = Origin(s, selection);
        if (item.Kind != "queue" && s.Accounts.Any(a => a.ImportedFrom is {} previous &&
            previous.Provider == origin.Provider && previous.ResourceFingerprint == origin.ResourceFingerprint &&
            previous.Scope == origin.Scope && previous.ExternalName == origin.ExternalName && !existing.Contains(a.Id)))
            return Result<ImportPreview>.Failure("This observed identity is already linked to another account. Check its owner and name.", ErrorType.Conflict);
        if (item.Kind == "client" && s.Accounts.Any(a => MatchesClient(a, item) && a.TargetId != target))
            return Result<ImportPreview>.Failure("This client is already documented for another owner.", ErrorType.Conflict);
        var needsOrigin = false;
        if (existing.Length == 1)
        {
            var prior = item.Kind == "queue" ? s.MessageBrokers.Single(b => b.Id == target).Queues?.First(q => q.Id == existing[0]).ImportedFrom
                : s.Accounts.Single(a => a.Id == existing[0]).ImportedFrom;
            needsOrigin = prior is null;
            if (prior is not null && (prior.Provider != origin.Provider || prior.ResourceFingerprint != origin.ResourceFingerprint ||
                prior.Scope != origin.Scope || NameKey(prior.Provider, prior.ExternalName) != NameKey(origin.Provider, origin.ExternalName) ||
                prior.NativeId != origin.NativeId))
                return Result<ImportPreview>.Failure("This inventory name belongs to a different observed scope.", ErrorType.Conflict);
        }
        var link = instance is not null && item.Kind != "client" && !instance.Dependencies.Any(d =>
            d.TargetId == target && d.TargetKind == Kind(selection) && existing.Length == 1 &&
            (item.Kind == "queue" ? d.ChannelId == existing[0] &&
                (selection.Interaction == DependencyInteraction.DependsOn || d.Interaction == selection.Interaction)
                : d.AccountId == existing[0]));
        var destination = Kind(selection) switch {
            TargetKind.Application => application?.Name, TargetKind.MessageBroker => s.MessageBrokers.FirstOrDefault(b => b.Id == target)?.Name,
            _ => s.DataStores.FirstOrDefault(d => d.Id == target)?.Name
        };
        if (destination is null) return Result<ImportPreview>.Failure("Inventory target no longer exists.", ErrorType.Conflict);
        if (selection.RequireEvidence)
        {
            // Repeat the uniqueness and environment checks under the inventory lock.
            var candidate = new DiscoveryCandidate(item, DiscoveryMatch.Documented, existing.Cast<Guid?>().FirstOrDefault(),
                OwnerInstanceId: item.Kind == "client" && existing.Length != 0 ? instance?.Id : null);
            if (activity is null || !ApplicationLinks.Resolve(s, source, [candidate], activity).Matches.Any(m =>
                m.InstanceId == instance?.Id && m.Disposition != LinkDisposition.CheckExisting))
                return MissingEvidence();
        }
        return Result<ImportPreview>.Success(new(selection, source.UpdatedAt, existing.Cast<Guid?>().FirstOrDefault(), destination, link,
            target.Value, origin.ResourceFingerprint, needsOrigin, application?.Name, application?.Id, instance?.EnvironmentId));
    }

    private static TargetKind Kind(ImportSelection selection) => selection.Item.Kind == "client" ? TargetKind.Application :
        selection.Provider is "rabbitmq" or "servicebus" ? TargetKind.MessageBroker : TargetKind.DataStore;

    private static InventoryOrigin Origin(Snapshot s, ImportSelection selection)
    {
        var fingerprint = ReviewSources.Scope(s, new(selection.Provider, selection.IntegrationId, "", null, []));
        // RabbitMQ internal users live on the broker. A vhost's permission and topology evidence has narrower scope.
        if (selection is { Provider: "rabbitmq", Item.Kind: "account" })
        {
            var broker = s.RabbitMqIntegrations.Single(x => x.Id == selection.IntegrationId);
            fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { broker.Endpoint, broker.MessageBrokerId })));
        }
        return new(selection.Provider, selection.IntegrationId, fingerprint, selection.Item.Scope, selection.Item.Name, selection.Item.Coverage, selection.Item.NativeId);
    }

    private static bool MatchesClient(Models.Account a, ObservedItem item) =>
        a.TargetKind == TargetKind.Application && a.AuthKind == AuthKind.OAuthClient &&
        a.Parameters?.GetValueOrDefault("keycloakClientId") == item.Name &&
        Uri.TryCreate(a.Parameters?.GetValueOrDefault("keycloakIssuer"), UriKind.Absolute, out var issuer) &&
        KeycloakRealm.Valid(issuer) && KeycloakRealm.Identity(issuer) == item.Scope;

    // Azure Resource Manager addresses Service Bus queues case-insensitively
    // and encodes path separators as '~'. RabbitMQ names remain exact.
    internal static string NameKey(string provider, string name) =>
        provider == "servicebus" ? name.Replace('/', '~').ToUpperInvariant() : name;

    private static Guid[] Existing(Snapshot s, ImportSelection selection, Guid target)
    {
        var item = selection.Item;
        if (item.Kind == "queue")
        {
            var key = NameKey(selection.Provider, item.Name);
            return s.MessageBrokers.First(b => b.Id == target).Queues?
                .Where(q => NameKey(selection.Provider, q.Name) == key).Select(q => q.Id).ToArray() ?? [];
        }
        return s.Accounts.Where(a => a.TargetId == target && a.TargetKind == Kind(selection) && (item.Kind == "client"
                ? MatchesClient(a, item)
                : a.AuthKind == AuthKind.UserPassword && a.UserName == item.Name && (selection.Provider != "mongodb" || a.Parameters?.GetValueOrDefault("authSource") == item.Scope)))
            .Select(a => a.Id).ToArray();
    }

    public async Task<Result<ImportReceipt>> ApplyAsync(ImportPreview preview, CancellationToken ct, Func<Snapshot, ImportPreview, bool>? allowed = null)
    {
        var selection = preview.Selection;
        var (observed, activity) = await CheckAsync(selection, ct);
        if (!observed.IsSuccess) return Result<ImportReceipt>.Failure(observed.Error!, observed.ErrorType!.Value);
        return await CommitAsync(preview, observed.Value!, activity, allowed, null, ct);
    }

    private async Task<Result<ImportReceipt>> CommitAsync(ImportPreview preview, ImportPreview observed, ClientActivity? activity,
        Func<Snapshot, ImportPreview, bool>? allowed, DiscoverySchedule? automation, CancellationToken ct)
    {
        var selection = preview.Selection;
        var actor = user.UserName;
        Guid? findingId = null;
        var result = Result<ImportReceipt>.Failure("Inventory or connection changed. Preview the import again.", ErrorType.Conflict);
        var recordedOrigin = false;
        await store.UpdateAsync(s =>
        {
            if (allowed is not null && !allowed(s, preview))
            {
                result = Result<ImportReceipt>.Failure("Permission to import this inventory changed.", ErrorType.Unauthorized);
                return s;
            }
            var source = Source(s, selection);
            if (source is null || source.UpdatedAt != preview.ConnectionVersion) return s;
            var current = Prepare(s, observed.Selection, source, activity).Value;
            if (current is null || current.Selection.Item.Coverage != preview.Selection.Item.Coverage ||
                current.ResourceFingerprint != preview.ResourceFingerprint || current.Destination != preview.Destination ||
                current.DestinationId != preview.DestinationId || current.Application != preview.Application || current.ApplicationId != preview.ApplicationId ||
                current.EnvironmentId != preview.EnvironmentId ||
                current.RecordOrigin && !preview.RecordOrigin || current.LinkDependency && !preview.LinkDependency || preview.ExistingId.HasValue && current.ExistingId != preview.ExistingId) return s;
            if (automation is not null)
            {
                if (!current.LinkDependency || current.RecordOrigin || current.ExistingId is null) return s;
                actor = s.SecurityContext.Users.Single(u => u.Id == automation.OwnerId).UserName;
            }
            var item = selection.Item;
            var now = DateTime.UtcNow;
            var origin = Origin(s, selection) with { RecordedAt = now };
            var id = current.ExistingId ?? Guid.NewGuid();
            var isClient = item.Kind == "client";
            var target = isClient ? selection.InstanceId!.Value : source.TargetId!.Value;
            var kind = Kind(selection);
            if (current.ExistingId is null)
            {
                if (item.Kind == "queue")
                    s = s with { MessageBrokers = s.MessageBrokers.Select(b => b.Id == target ? b with {
                        Queues = [.. b.Queues ?? [], new BrokerQueue(id, item.Name, null) { ImportedFrom = origin }], UpdatedAt = now } : b).ToArray() };
                else
                {
                    Dictionary<string, string>? parameters = isClient ? new() { ["keycloakIssuer"] = item.Scope, ["keycloakClientId"] = item.Name }
                        : selection.Provider == "mongodb" ? new() { ["authSource"] = item.Scope } : null;
                    var account = new Models.Account(id, target, kind, isClient ? AuthKind.OAuthClient : AuthKind.UserPassword,
                        new(SecretBindingKind.None, null, null), isClient ? null : item.Name, parameters, [], [], now, now) { ImportedFrom = origin };
                    s = s with { Accounts = [.. s.Accounts, account] };
                }
            }
            if (current.RecordOrigin)
            {
                if (item.Kind == "queue")
                    s = s with { MessageBrokers = s.MessageBrokers.Select(b => b.Id != target ? b : b with {
                        Queues = b.Queues!.Select(q => q.Id == id ? q with { ImportedFrom = origin } : q).ToArray(), UpdatedAt = now
                    }).ToArray() };
                else
                    s = s with { Accounts = s.Accounts.Select(a => a.Id == id ? a with { ImportedFrom = origin, UpdatedAt = now } : a).ToArray() };
                recordedOrigin = true;
            }
            Guid? dependencyId = null;
            if (current.LinkDependency)
            {
                var dep = new ApplicationInstanceDependency(Guid.NewGuid(), target, kind, null,
                    item.Kind == "queue" ? DependencyAuthKind.None : DependencyAuthKind.Account, item.Kind == "queue" ? null : id, null,
                    Interaction: selection.Interaction, ChannelId: item.Kind == "queue" ? id : null)
                    { DiscoveryConfirmedAt = selection.RequireEvidence ? now : null };
                if (selection.RequireEvidence) dependencyId = dep.Id;
                s = s with { Applications = s.Applications.Select(a => a.Instances.Any(i => i.Id == selection.InstanceId)
                    ? a with { UpdatedAt = now, Instances = a.Instances.Select(i => i.Id == selection.InstanceId
                        ? i with { Dependencies = [.. i.Dependencies, dep], UpdatedAt = now } : i).ToArray() } : a).ToArray() };
            }
            result = Result<ImportReceipt>.Success(new(id, current.ExistingId is null, current.LinkDependency));
            return DiscoveryQueue.Accept(s, source, selection, id, dependencyId, now, automation is not null, out findingId);
        }, ct);
        if (result.Value is { } receipt && (receipt.Created || receipt.Linked || recordedOrigin || findingId.HasValue))
            await audit.LogAsync(AuditHelper.CreateLog(automation is null ? AuditAction.IntegrationReviewImported : AuditAction.DiscoveryLinkAutoAccepted,
                AuditArea.IntegrationReview, actor, automation?.OwnerId ?? user.UserId, receipt.InventoryId,
                new { selection.Provider, selection.IntegrationId, selection.Item, selection.InstanceId, selection.Interaction,
                    selection.RequireEvidence, FindingId = findingId, ScheduleId = automation?.Id, ScheduleRevision = automation?.Revision,
                    RequiredScans = automation?.AutoAcceptAfter, Run = automation?.RunId }), ct);
        return result;
    }
}
