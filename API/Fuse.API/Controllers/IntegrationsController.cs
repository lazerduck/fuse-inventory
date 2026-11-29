using Fuse.API.CurrentUser;
using Fuse.Core.Areas.CosmosDbIntegration;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Areas.KeycloakIntegration;
using Fuse.Core.Areas.KumaIntegration;
using Fuse.Core.Areas.MongoDbIntegration;
using Fuse.Core.Areas.PostgreSqlIntegration;
using Fuse.Core.Areas.RabbitMqIntegration;
using Fuse.Core.Areas.RedisIntegration;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Areas.ServiceBusIntegration;
using Fuse.Core.Areas.SqlIntegration;
using Fuse.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Fuse.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class IntegrationsController(IFuseStore store, RequestPermissions permissions) : ControllerBase
{
    [HttpGet, SwaggerOperation(OperationId = "integrationsList")]
    [RequirePermissionKey(KumaIntegrationPermissions.ReadKey, SecretProviderPermissions.ReadKey, SqlIntegrationPermissions.ReadKey,
        RedisIntegrationPermissions.ReadKey, RabbitMqIntegrationPermissions.ReadKey, PostgreSqlIntegrationPermissions.ReadKey,
        MongoDbIntegrationPermissions.ReadKey, KeycloakIntegrationPermissions.ReadKey, ServiceBusIntegrationPermissions.ReadKey,
        CosmosDbIntegrationPermissions.ReadKey)]
    public async Task<ActionResult<IReadOnlyList<ConfiguredIntegration>>> List(CancellationToken ct)
    {
        var snapshot = await store.GetAsync(ct);
        return Ok(ConfiguredIntegration.Visible(snapshot, key => permissions.Allows(User, snapshot, key)));
    }
}
