using Fuse.Core.Areas.CosmosDbIntegration;
using Fuse.Core.Areas.KeycloakIntegration;
using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Areas.MongoDbIntegration;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.RedisIntegration;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Areas.Security;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Areas.SqlIntegration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Fuse.MCP;

public sealed record McpPermissionRequirement(IReadOnlyList<string> AnyOf) : IAuthorizationRequirement;

public sealed class McpAuthorizationPolicies(IEnumerable<AreaPermissions> catalogs) : IConfigureOptions<AuthorizationOptions>
{
    public const string InventoryRead = "mcp:inventory:read";
    public const string RelationshipRead = "mcp:relationships:read";
    internal static readonly IReadOnlyList<string> RelationshipReadKeys = [
        Fuse.Core.Areas.Application.ApplicationPermissions.ReadKey, SecretProviderPermissions.ReadKey,
        .. new[] { InventoryEntityType.DataStore, InventoryEntityType.MessageBroker, InventoryEntityType.Account,
            InventoryEntityType.Identity, InventoryEntityType.Position, InventoryEntityType.Platform,
            InventoryEntityType.Risk, InventoryEntityType.ExternalResource }.Select(InventoryReadTools.ReadPermission)
    ];
    public const string IntegrationRead = "mcp:integrations:read";
    internal static readonly IReadOnlyList<string> IntegrationReadKeys = [
        KumaIntegrationPermissions.ReadKey, SecretProviderPermissions.ReadKey, SqlIntegrationPermissions.ReadKey,
        RedisIntegrationPermissions.ReadKey, RabbitMqIntegrationPermissions.ReadKey, PostgreSqlIntegrationPermissions.ReadKey,
        MongoDbIntegrationPermissions.ReadKey, KeycloakIntegrationPermissions.ReadKey, ServiceBusIntegrationPermissions.ReadKey,
        CosmosDbIntegrationPermissions.ReadKey
    ];

    public void Configure(AuthorizationOptions options)
    {
        foreach (var key in catalogs.SelectMany(c => c.GetPermissions()).Distinct(StringComparer.OrdinalIgnoreCase))
            options.AddPolicy(key, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new McpPermissionRequirement([key])));

        // Discovery has no entityType argument. Show generic read tools if any supported
        // entity is readable; their handlers still authorize the requested entity type.
        options.AddPolicy(InventoryRead, policy => policy.RequireAuthenticatedUser()
            .AddRequirements(new McpPermissionRequirement(Enum.GetValues<InventoryEntityType>()
                .Select(InventoryReadTools.ReadPermission).Distinct().ToArray())));
        options.AddPolicy(RelationshipRead, policy => policy.RequireAuthenticatedUser()
            .AddRequirements(new McpPermissionRequirement(RelationshipReadKeys)));
        options.AddPolicy(IntegrationRead, policy => policy.RequireAuthenticatedUser()
            .AddRequirements(new McpPermissionRequirement(IntegrationReadKeys)));
    }
}

public sealed class McpPermissionHandler(McpToolAuthorization authorization)
    : AuthorizationHandler<McpPermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, McpPermissionRequirement requirement)
    {
        foreach (var permission in requirement.AnyOf)
        {
            if (!await authorization.HasPermissionAsync(context.User, permission, default)) continue;
            context.Succeed(requirement);
            return;
        }
    }
}
