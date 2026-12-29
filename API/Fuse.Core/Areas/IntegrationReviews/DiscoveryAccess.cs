using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.IntegrationReviews;

public static class DiscoveryAccess
{
    public static ImportSelection Probe(string provider, Guid integrationId) => new(provider, integrationId,
        new(provider is "rabbitmq" or "servicebus" ? "queue" : provider == "keycloak" ? "client" : "account", "", ""));

    public static bool Read(ImportSelection item, Func<string, bool> can)
    {
        if (item.Item is null || !can(IntegrationReviewPermissions.ImportKey) || !can(IntegrationReviewPermissions.ReadKey)
            || !can(item.Provider + "integrations:read") || item.InstanceId.HasValue && !can(ApplicationPermissions.ReadKey)) return false;
        var target = item.Provider switch {
            "rabbitmq" or "servicebus" => MessageBrokerPermissions.ReadKey,
            "keycloak" => ApplicationPermissions.ReadKey,
            "redis" or "postgresql" or "mongodb" => DataStorePermissions.ReadKey,
            _ => null
        };
        return target is not null && can(target) && (item.Item.Kind == "queue" || can(AccountPermissions.ReadKey));
    }

    public static bool Write(ImportPreview preview, Func<string, bool> can)
    {
        if (!Read(preview.Selection, can) || preview.LinkDependency && !can(ApplicationPermissions.UpdateInstanceKey)) return false;
        if (preview.ExistingId.HasValue && !preview.RecordOrigin) return true;
        return can(preview.Selection.Item.Kind == "queue" ? MessageBrokerPermissions.UpdateKey :
            preview.RecordOrigin ? AccountPermissions.UpdateKey : AccountPermissions.CreateKey);
    }

    // A schedule survives logout. Only durable grants on an enabled user can
    // authorise it. Never retain a session, an API key, or temporary group claims.
    internal static Func<string, bool> Grants(Snapshot s, Guid? owner)
    {
        var user = s.SecurityContext.Users.FirstOrDefault(u => u.Id == owner && !u.IsDisabled);
        if (user is null) return _ => false;
        if (user.IsAdmin) return _ => true;
        var permissions = s.SecurityContext.Roles.Where(role => user.RoleIds.Contains(role.Id))
            .SelectMany(role => role.Permissions).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return permissions.Contains;
    }

    internal static bool Configure(ReviewSource source, Func<string, bool> can) =>
        Read(Probe(source.Provider, source.Id), can) && can(IntegrationReviewPermissions.ManageKey)
        && can(IntegrationReviewPermissions.RefreshKey)
        && (!SupportsLinks(source.Provider) || can(ApplicationPermissions.ReadKey));

    internal static bool SupportsLinks(string provider) => provider is "postgresql" or "rabbitmq" or "keycloak";

    internal static bool Automate(ReviewSource source, Func<string, bool> can) =>
        source.Provider is "postgresql" or "rabbitmq" && Configure(source, can) && can(ApplicationPermissions.UpdateInstanceKey);

    internal static bool Visible(DiscoverySchedule plan, DiscoveryFinding finding, Func<string, bool> can) =>
        Read(new(plan.Provider, plan.IntegrationId, finding.Candidate.Item,
            finding.Link?.InstanceId ?? finding.Candidate.OwnerInstanceId), can);
}
