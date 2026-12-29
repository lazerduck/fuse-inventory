using Fuse.API.CurrentUser;
using Fuse.Core.Areas.IntegrationReviews;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Microsoft.AspNetCore.Mvc;
using static Fuse.Core.Areas.IntegrationReviews.IntegrationReviewPermissions;

namespace Fuse.API.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/Discovery")]
public sealed class DiscoveryController(IFuseStore store, DiscoveryScheduleService service, RequestPermissions permissions) : ControllerBase
{
    private bool Can(Snapshot s, string key) => permissions.Allows(User, s, key);
    private IActionResult Respond(Result result) => result.IsSuccess ? NoContent() :
        StatusCode(result.ErrorType switch { ErrorType.Conflict => 409, ErrorType.Unauthorized => 403, _ => 400 },
            new { error = result.Error });

    [HttpGet, SwaggerOperation(OperationId = "discoveryBoard"), RequirePermissionKey(ImportKey)]
    public async Task<ActionResult<IReadOnlyList<DiscoveryConnection>>> Board(CancellationToken ct)
    {
        var s = await store.GetAsync(ct);
        if (!Can(s, ReadKey)) return StatusCode(403);
        return Ok(service.Board(s, User.IsUserAuth() ? User.GetPrincipalId() : null, key => Can(s, key)));
    }

    [HttpPut("schedules"), SwaggerOperation(OperationId = "discoverySaveSchedule"), RequirePermissionKey(ManageKey)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Save(SaveDiscoverySchedule input, CancellationToken ct) =>
        User.IsUserAuth() ? Respond(await service.SaveAsync(input, Can, ct)) : StatusCode(403);

    [HttpDelete("schedules/{id:guid}"), SwaggerOperation(OperationId = "discoveryRemoveSchedule"), RequirePermissionKey(ManageKey)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Remove(Guid id, [FromQuery] Guid revision, CancellationToken ct) =>
        User.IsUserAuth() ? Respond(await service.RemoveAsync(id, revision, Can, ct)) : StatusCode(403);

    [HttpPost("schedules/{id:guid}/run"), SwaggerOperation(OperationId = "discoveryRunNow"), RequirePermissionKey(RefreshKey)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Run(Guid id, [FromQuery] Guid revision, CancellationToken ct) =>
        User.IsUserAuth() ? Respond(await service.RunNowAsync(id, revision, Can, ct)) : StatusCode(403);

    [HttpPost("findings/{id:guid}"), SwaggerOperation(OperationId = "discoveryDecide"), RequirePermissionKey(ManageKey)]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Decide(Guid id, ReviewDecision input, CancellationToken ct) =>
        User.IsUserAuth() ? Respond(await service.DecideAsync(id, input, Can, ct)) : StatusCode(403);
}
