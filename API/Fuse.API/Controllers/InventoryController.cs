using Fuse.API.CurrentUser;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.DataStore;
using Fuse.Core.Areas.Inventory;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Commands;
using Fuse.Core.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace Fuse.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class InventoryController(InventoryEditService edits, RequestPermissions permissions) : ControllerBase
{
    [HttpPost("bulk-edit")]
    [SwaggerOperation(OperationId = "inventoryBulkEdit")]
    [RequirePermissionKey(ApplicationPermissions.UpdateKey, DataStorePermissions.UpdateKey, PlatformPermissions.UpdateKey)]
    [ProducesResponseType<InventoryEditResponse>(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(403)]
    [ProducesResponseType(409)]
    public async Task<ActionResult<InventoryEditResponse>> BulkEdit([FromBody] BulkInventoryEdit command)
    {
        var result = await edits.EditAsync(command, (snapshot, key) => permissions.Allows(User, snapshot, key));
        if (result.IsSuccess) return Ok(result.Value);
        return result.ErrorType switch
        {
            ErrorType.Unauthorized => StatusCode(403, new { error = result.Error }),
            ErrorType.Conflict => Conflict(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error })
        };
    }
}
