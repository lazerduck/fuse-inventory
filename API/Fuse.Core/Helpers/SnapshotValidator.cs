using System;
using System.Linq;
using Fuse.Core.Models;

namespace Fuse.Core.Helpers;

public static class SnapshotValidator
{
    // Health history, ownership and dependency targets use the instance ID alone.
    // Check the merged snapshot under the write lock. An existing collision must
    // remain repairable, but no writer can add another copy or a different owner.
    public static IEnumerable<string> ValidateInstanceIdChanges(Snapshot? previous, Snapshot next)
    {
        if (ReferenceEquals(previous?.Applications, next.Applications))
            yield break;

        var seen = new HashSet<Guid>();
        var duplicates = new HashSet<Guid>();
        foreach (var app in next.Applications)
            foreach (var instance in app.Instances)
                if (!seen.Add(instance.Id))
                    duplicates.Add(instance.Id);

        if (duplicates.Count == 0)
            yield break;

        IEnumerable<(Guid InstanceId, Guid ApplicationId)> Owners(Snapshot? snapshot)
        {
            if (snapshot is null) yield break;
            foreach (var app in snapshot.Applications)
                foreach (var instance in app.Instances)
                    if (duplicates.Contains(instance.Id))
                        yield return (instance.Id, app.Id);
        }

        var existing = Owners(previous).CountBy(owner => owner).ToDictionary();
        foreach (var (owner, count) in Owners(next).CountBy(owner => owner))
            if (count > existing.GetValueOrDefault(owner))
                yield return $"Duplicate instance ID {owner.InstanceId} in application {owner.ApplicationId}. Each instance needs a unique ID.";
    }

    // Older inventories can contain dangling environment scopes. Let operators repair them
    // while preventing a concurrent update, import or undo from adding another one.
    public static IEnumerable<string> ValidateEnvironmentScopeChanges(Snapshot? previous, Snapshot next)
    {
        if (ReferenceEquals(previous?.Environments, next.Environments)
            && ReferenceEquals(previous?.KumaIntegrations, next.KumaIntegrations)
            && ReferenceEquals(previous?.ResponsibilityAssignments, next.ResponsibilityAssignments))
            return [];

        static IEnumerable<(string Kind, Guid Owner, Guid? Environment)> MissingScopes(Snapshot snapshot)
        {
            var environments = snapshot.Environments.Select(e => e.Id).ToHashSet();
            foreach (var kuma in snapshot.KumaIntegrations)
                foreach (var environment in kuma.EnvironmentIds)
                    if (!environments.Contains(environment))
                        yield return ("Kuma integration", kuma.Id, environment);
            foreach (var assignment in snapshot.ResponsibilityAssignments)
                if (assignment.Scope == ResponsibilityScope.Environment
                    && (assignment.EnvironmentId is not Guid id || !environments.Contains(id)))
                    yield return ("Responsibility assignment", assignment.Id, assignment.EnvironmentId);
        }

        return MissingScopes(next).Except(previous is null ? [] : MissingScopes(previous))
            .Select(scope => $"{scope.Kind} {scope.Owner}: the scoped environment does not exist.");
    }

    public static List<string> Validate(Snapshot s)
    {
        var errs = new List<string>();

        // Check for duplicate Tag IDs before ToDictionary
        var tagIdGroups = s.Tags.GroupBy(t => t.Id).ToList();
        if (tagIdGroups.Any(g => g.Count() > 1))
        {
            errs.Add("Duplicate Tag Ids detected");
        }

        // Use ToDictionary only if no duplicates
        var tags = tagIdGroups.Any(g => g.Count() > 1)
            ? tagIdGroups.Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First())
            : s.Tags.ToDictionary(x => x.Id);
        var envs = s.Environments.ToDictionary(x => x.Id);
        var platforms = s.Platforms.ToDictionary(x => x.Id);
        var apps = s.Applications.ToDictionary(x => x.Id);
        var dataStores = s.DataStores.ToDictionary(x => x.Id);
        var externals = s.ExternalResources.ToDictionary(x => x.Id);
        var messageBrokers = s.MessageBrokers.ToDictionary(x => x.Id);
        var identities = s.Identities.ToDictionary(x => x.Id);
        var accounts = s.Accounts.ToDictionary(x => x.Id);

        // Helper to get all instance IDs
        var allInstanceIds = apps.Values.SelectMany(a => a.Instances).Select(i => i.Id).ToHashSet();

        bool TargetExists(TargetKind kind, Guid id) => kind switch
        {
            TargetKind.Application => apps.SelectMany(app => app.Value.Instances).Any(inst => inst.Id == id),
            TargetKind.DataStore => dataStores.ContainsKey(id),
            TargetKind.External => externals.ContainsKey(id),
            TargetKind.MessageBroker => messageBrokers.ContainsKey(id),
            _ => false
        };

        void TagsMustExist(IEnumerable<Guid> tagIds, string path)
        {
            foreach (var tagId in tagIds)
                if (!tags.ContainsKey(tagId)) errs.Add($"{path}: tag {tagId} not found");
        }

        // Platforms
        foreach (var platform in s.Platforms)
        {
            TagsMustExist(platform.TagIds, $"Platform {platform.Id}");
            if (platform.Nodes is { Count: > 0 })
            {
                if (platform.Kind != PlatformKind.Cluster)
                    errs.Add($"Platform {platform.Id}: nodes are only valid for clusters");
                if (platform.Nodes.Any(node => string.IsNullOrWhiteSpace(node.DisplayName)))
                    errs.Add($"Platform {platform.Id}: node display names cannot be empty");
                if (platform.Nodes.GroupBy(node => node.DisplayName, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
                    errs.Add($"Platform {platform.Id}: node display names must be unique");
            }
        }

        // DataStores
        foreach (var ds in s.DataStores)
        {
            if (!envs.ContainsKey(ds.EnvironmentId))
                errs.Add($"DataStore {ds.Id}: environment {ds.EnvironmentId} not found");
            if (ds.PlatformId is Guid pid && !platforms.ContainsKey(pid))
                errs.Add($"DataStore {ds.Id}: platform {ds.PlatformId} not found");
            TagsMustExist(ds.TagIds, $"DataStore {ds.Id}");
        }

        if (s.RedisIntegrations.GroupBy(i => i.Id).Any(g => g.Count() > 1))
            errs.Add("Duplicate Redis integration Ids detected");
        foreach (var integration in s.RedisIntegrations)
        {
            if (!dataStores.TryGetValue(integration.DataStoreId, out var dataStore))
                errs.Add($"Redis integration {integration.Id}: data store {integration.DataStoreId} not found");
            else if (!string.Equals(dataStore.Kind, "redis", StringComparison.OrdinalIgnoreCase))
                errs.Add($"Redis integration {integration.Id}: data store must have kind Redis");
        }

        if (s.PostgreSqlIntegrations.GroupBy(i => i.Id).Any(g => g.Count() > 1))
            errs.Add("Duplicate PostgreSql integration Ids detected");
        foreach (var integration in s.PostgreSqlIntegrations)
        {
            if (!dataStores.TryGetValue(integration.DataStoreId, out var dataStore))
                errs.Add($"PostgreSql integration {integration.Id}: data store {integration.DataStoreId} not found");
            else if (!string.Equals(dataStore.Kind, "postgresql", StringComparison.OrdinalIgnoreCase))
                errs.Add($"PostgreSql integration {integration.Id}: data store must have kind PostgreSql");
        }

        if (s.PostgreSqlIntegrations.GroupBy(i => i.DataStoreId).Any(g => g.Count() > 1)) errs.Add("Duplicate PostgreSQL integration data stores.");
        if (s.KeycloakIntegrations.GroupBy(i => i.Id).Any(g => g.Count() > 1))
            errs.Add("Duplicate Keycloak integration IDs.");
        if (s.MongoDbIntegrations.GroupBy(i => i.Id).Any(g => g.Count() > 1))
            errs.Add("Duplicate MongoDb integration Ids detected");
        foreach (var integration in s.MongoDbIntegrations)
        {
            if (!dataStores.TryGetValue(integration.DataStoreId, out var dataStore))
                errs.Add($"MongoDb integration {integration.Id}: data store {integration.DataStoreId} not found");
            else if (!string.Equals(dataStore.Kind, "mongodb", StringComparison.OrdinalIgnoreCase))
                errs.Add($"MongoDb integration {integration.Id}: data store must have kind MongoDb");
        }

        if (s.MongoDbIntegrations.GroupBy(i => i.DataStoreId).Any(g => g.Count() > 1)) errs.Add("Duplicate MongoDB integration data stores.");
        if (s.ServiceBusIntegrations.GroupBy(i => i.Id).Any(g => g.Count() > 1)
            || s.ServiceBusIntegrations.GroupBy(i => i.MessageBrokerId).Any(g => g.Count() > 1))
            errs.Add("Duplicate Azure Service Bus integration.");
        foreach (var integration in s.ServiceBusIntegrations)
            if (!messageBrokers.TryGetValue(integration.MessageBrokerId, out var broker)
                || !string.Equals(broker.Kind, "Azure Service Bus", StringComparison.OrdinalIgnoreCase))
                errs.Add("Service Bus integration requires an Azure Service Bus message broker.");
        if (s.CosmosDbIntegrations.GroupBy(i => i.Id).Any(g => g.Count() > 1)
            || s.CosmosDbIntegrations.GroupBy(i => i.DataStoreId).Any(g => g.Count() > 1))
            errs.Add("Duplicate Azure Cosmos DB integration.");
        foreach (var integration in s.CosmosDbIntegrations)
            if (!dataStores.TryGetValue(integration.DataStoreId, out var cosmosStore)
                || !string.Equals(cosmosStore.Kind, "Azure Cosmos DB", StringComparison.OrdinalIgnoreCase))
                errs.Add("Cosmos DB integration requires an Azure Cosmos DB data store.");
        foreach(var integration in s.RabbitMqIntegrations)
            if (!messageBrokers.TryGetValue(integration.MessageBrokerId, out var broker) || !string.Equals(broker.Kind,"RabbitMQ",StringComparison.OrdinalIgnoreCase))
                errs.Add("RabbitMQ integration requires an existing RabbitMQ message broker.");
        if(s.RabbitMqIntegrations.GroupBy(x=>x.MessageBrokerId).Any(x=>x.Count()>1) || s.RabbitMqIntegrations.GroupBy(x=>x.Id).Any(x=>x.Count()>1)) errs.Add("Duplicate RabbitMQ integration.");
        // Applications and Instances
        var workloads = new HashSet<Guid>();
        foreach (var app in s.Applications)
        {
            TagsMustExist(app.TagIds, $"Application {app.Id}");

            foreach (var inst in app.Instances)
            {
                if (!envs.ContainsKey(inst.EnvironmentId))
                    errs.Add($"ApplicationInstance {inst.Id}: environment {inst.EnvironmentId} not found");
                if (inst.PlatformId is Guid ipid && !platforms.ContainsKey(ipid))
                    errs.Add($"ApplicationInstance {inst.Id}: platform {inst.PlatformId} not found");
                TagsMustExist(inst.TagIds, $"ApplicationInstance {inst.Id}");

                foreach (var entry in inst.DockerEvidence ?? [])
                    if (!inst.PlatformId.HasValue || entry is null || entry.WorkloadId == Guid.Empty ||
                        entry.SourceId == Guid.Empty || entry.ConfirmedAt == default || !workloads.Add(entry.WorkloadId))
                        errs.Add($"ApplicationInstance {inst.Id}: invalid or duplicate Docker association");

                if (inst.Dependencies.Select(d => d.Id).Distinct().Count() != inst.Dependencies.Count)
                    errs.Add($"ApplicationInstance {inst.Id}: duplicate dependency IDs");

                foreach (var dep in inst.Dependencies)
                {
                    if (!TargetExists(dep.TargetKind, dep.TargetId))
                        errs.Add($"ApplicationInstance {inst.Id}: dependency {dep.TargetKind}/{dep.TargetId} not found");
                    
                    if (DependencyRules.Validate(dep, messageBrokers.GetValueOrDefault(dep.TargetId)) is {} problem)
                        errs.Add($"ApplicationInstance {inst.Id}: dependency {dep.Id}: {problem}");

                    // Validate dependency auth references
                    if (dep.AuthKind == DependencyAuthKind.Account && dep.AccountId is Guid aid && !accounts.ContainsKey(aid))
                        errs.Add($"ApplicationInstance {inst.Id}: dependency account {aid} not found");
                    if (dep.AuthKind == DependencyAuthKind.Identity && dep.IdentityId is Guid iid && !identities.ContainsKey(iid))
                        errs.Add($"ApplicationInstance {inst.Id}: dependency identity {iid} not found");
                }
            }
        }

        // Accounts
        foreach (var acc in s.Accounts)
        {
            // Older accounts may target an application directly instead of one of its instances.
            var isLegacyApplicationTarget = acc.TargetKind == TargetKind.Application && apps.ContainsKey(acc.TargetId);
            if (!isLegacyApplicationTarget && !TargetExists(acc.TargetKind, acc.TargetId))
                errs.Add($"Account {acc.Id}: target {acc.TargetKind}/{acc.TargetId} not found");
            TagsMustExist(acc.TagIds, $"Account {acc.Id}");
        }

        // Identities
        foreach (var identity in s.Identities)
        {
            // Validate owner instance exists (if specified)
            if (identity.OwnerInstanceId is Guid ownerInstId && !allInstanceIds.Contains(ownerInstId))
                errs.Add($"Identity {identity.Id}: owner instance {ownerInstId} not found");
            
            TagsMustExist(identity.TagIds, $"Identity {identity.Id}");

            // Validate identity assignments
            foreach (var assignment in identity.Assignments)
            {
                if (!TargetExists(assignment.TargetKind, assignment.TargetId))
                    errs.Add($"Identity {identity.Id}: assignment target {assignment.TargetKind}/{assignment.TargetId} not found");
            }
        }

        // ExternalResources
        foreach (var er in s.ExternalResources)
            TagsMustExist(er.TagIds, $"ExternalResource {er.Id}");

        // MessageBrokers
        foreach (var mb in s.MessageBrokers)
        {
            if (!envs.ContainsKey(mb.EnvironmentId))
                errs.Add($"MessageBroker {mb.Id}: environment {mb.EnvironmentId} not found");
            if (DependencyRules.ValidateChannels(mb) is {} issue)
                errs.Add($"MessageBroker {mb.Id}: {issue}");
            TagsMustExist(mb.TagIds, $"MessageBroker {mb.Id}");
        }

        // Security users
        if (s.SecurityContext.Users.Count > 0 && !s.SecurityContext.Users.Any(u => u.IsAdmin))
            errs.Add("At least one admin user is required for security settings.");

        var duplicateUsers = s.SecurityContext.Users
            .GroupBy(u => u.UserName, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        foreach (var user in duplicateUsers)
            errs.Add($"Duplicate security user name detected: {user}");

        if (s.SecurityContext.Users.Any(u => string.IsNullOrWhiteSpace(u.UserName)))
            errs.Add("Security user names cannot be empty.");

        foreach (var user in s.SecurityContext.Users)
        {
            var hasPassword = !string.IsNullOrWhiteSpace(user.PasswordHash) && !string.IsNullOrWhiteSpace(user.PasswordSalt);
            var passwordless = string.IsNullOrEmpty(user.PasswordHash) && string.IsNullOrEmpty(user.PasswordSalt);
            var hasEntraIdentity = user.EntraTenantId is { } tenant && tenant != Guid.Empty
                && user.EntraObjectId is { } objectId && objectId != Guid.Empty;
            if (!hasPassword && !(passwordless && hasEntraIdentity))
                errs.Add("Security user credentials are invalid.");
            if ((user.EntraTenantId is not null || user.EntraObjectId is not null) && !hasEntraIdentity)
                errs.Add("Entra identities require both tenant and object IDs.");
        }
        if (s.SecurityContext.Users.Where(u => u.EntraObjectId is not null)
            .GroupBy(u => (u.EntraTenantId, u.EntraObjectId)).Any(g => g.Count() > 1))
            errs.Add("An Entra identity cannot be linked to multiple Fuse users.");

        return errs;
    }
}
