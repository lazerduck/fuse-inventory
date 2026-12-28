using System.Security.Cryptography;
using System.Text.Json;
using Fuse.API.CurrentUser;
using Fuse.Core.Areas.Application;
using Fuse.Core.Areas.Platform;
using Fuse.Core.Areas.PlatformAgent;
using Fuse.Core.Helpers;
using Fuse.Core.Interfaces;
using Fuse.Core.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace Fuse.API.Controllers;

public sealed record DockerLinkPreview(string Workload, string Image, string Platform, string? Node,
    string Application, bool SetPlatform, string ConfirmationToken);
public sealed record ConfirmDockerLink(string ConfirmationToken);

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/discovery/docker")]
public sealed class DockerDiscoveryController(DockerDiscoveryService discovery, IFuseStore store, RequestPermissions access,
    IDataProtectionProvider protection) : ControllerBase
{
    private bool CanRead(Snapshot s) => access.Allows(User, s, PlatformPermissions.ReadKey) &&
        access.Allows(User, s, ApplicationPermissions.ReadKey);
    private bool CanLink(Snapshot s) => CanRead(s) && access.Allows(User, s, ApplicationPermissions.UpdateInstanceKey);
    private ITimeLimitedDataProtector Signer() => protection.CreateProtector("Fuse.DockerDiscovery.v1",
        User.GetPrincipalId()?.ToString() ?? "anonymous").ToTimeLimitedDataProtector();
    private ObjectResult Failed(Fuse.Core.Helpers.IResult result) => StatusCode(result.ErrorType switch {
        ErrorType.NotFound => 404, ErrorType.Unauthorized => 403, ErrorType.Conflict => 409, _ => 400
    }, new { error = result.Error });

    [HttpGet, SwaggerOperation(OperationId = "dockerDiscovery"), RequirePermissionKey(PlatformPermissions.ReadKey)]
    public async Task<ActionResult<IReadOnlyList<DockerHostView>>> Get(CancellationToken ct)
    {
        var s = await store.GetAsync(ct);
        if (!CanRead(s)) return StatusCode(403);
        return Ok(discovery.Discover(s));
    }

    [HttpPost("preview"), SwaggerOperation(OperationId = "dockerLinkPreview"), RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
    public async Task<ActionResult<DockerLinkPreview>> Preview(DockerSelection selection, CancellationToken ct)
    {
        var s = await store.GetAsync(ct);
        if (!CanLink(s)) return StatusCode(403);
        var result = discovery.Preview(s, selection);
        if (result.Value is not { } plan) return Failed(result);
        var token = Signer().Protect(JsonSerializer.Serialize(plan), TimeSpan.FromMinutes(5));
        return Ok(new DockerLinkPreview(plan.Workload, plan.Image, plan.Platform, plan.Node, plan.Application, plan.SetPlatform, token));
    }

    [HttpPost("confirm"), SwaggerOperation(OperationId = "dockerLinkConfirm"), RequirePermissionKey(ApplicationPermissions.UpdateInstanceKey)]
    public async Task<ActionResult<DockerReceipt>> Confirm(ConfirmDockerLink request, CancellationToken ct)
    {
        if (!CanLink(await store.GetAsync(ct))) return StatusCode(403);
        DockerLinkPlan? plan = null;
        if (request.ConfirmationToken is { Length: > 0 and <= 32768 })
        {
            try { plan = JsonSerializer.Deserialize<DockerLinkPlan>(Signer().Unprotect(request.ConfirmationToken)); }
            catch (Exception e) when (e is CryptographicException or JsonException or FormatException) { }
        }
        if (plan is null) return Conflict(new { error = "The confirmation has expired or changed. Preview again." });
        var result = await discovery.ApplyAsync(plan, CanLink, ct);
        return result.IsSuccess ? Ok(result.Value) : Failed(result);
    }
}
