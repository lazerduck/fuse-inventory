using Fuse.API.CurrentUser;
using Fuse.Core.Areas.Account;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.ExternalResource;
using Fuse.Core.Areas.Identity;
using Fuse.Core.Areas.MessageBroker;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.Position;
using Fuse.Core.Areas.Relationships;
using Fuse.Core.Areas.Risk;
using Fuse.Core.Areas.SecretProvider;
using Fuse.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Fuse.API.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/relationships")]
public sealed class RelationshipsController(IFuseStore store, RequestPermissions access) : ControllerBase
{
    [HttpGet, SwaggerOperation(OperationId = "inventoryRelationships")]
    [RequirePermissionKey(ApplicationPermissions.ReadKey, DataStorePermissions.ReadKey, PlatformPermissions.ReadKey,
        ExternalResourcePermissions.ReadKey, MessageBrokerPermissions.ReadKey, AccountPermissions.ReadKey,
        IdentityPermissions.ReadKey, PositionPermissions.ReadKey, RiskPermissions.ReadKey, SecretProviderPermissions.ReadKey)]
    public async Task<ActionResult<RelationshipMap>> Get(CancellationToken ct)
    {
        var snapshot = await store.GetAsync(ct);
        var permissions = new Dictionary<string, bool>();
        bool Can(string key) => permissions.TryGetValue(key, out var value) ? value :
            permissions[key] = access.Allows(User, snapshot, key);
        return Ok(InventoryRelationships.Build(snapshot, Can));
    }
}
