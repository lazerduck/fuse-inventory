using System.Security.Claims;
using Fuse.Core.Areas.Security;
using Fuse.Core.Areas.Security.Interfaces;
using Fuse.Core.Models;
using ModelContextProtocol;

namespace Fuse.MCP;

public sealed class McpToolAuthorization(
    IHttpContextAccessor contextAccessor,
    IFuseRoleService roleService,
    IEnumerable<AreaPermissions> permissionCatalogs)
{
    public async Task RequireAsync(string permissionKey, CancellationToken ct)
    {
        var user = contextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            throw new McpException("Authentication is required.");

        if (!await HasPermissionAsync(user, permissionKey, ct))
            throw new McpException($"The caller requires the '{permissionKey}' permission.");
    }

    internal Func<string, bool> RequireOnSnapshot(string permissionKey, Snapshot snapshot)
    {
        var can = ExplicitRoleGrants.For(contextAccessor.HttpContext?.User, snapshot.SecurityContext, requireAllRoles: true);
        if (!can(permissionKey)) throw new McpException($"The caller requires the '{permissionKey}' permission.");
        return can;
    }

    internal Func<string, bool> RequireAnyOnSnapshot(IReadOnlyList<string> permissionKeys, Snapshot snapshot)
    {
        var can = ExplicitRoleGrants.For(contextAccessor.HttpContext?.User, snapshot.SecurityContext, requireAllRoles: true);
        if (!permissionKeys.Any(can)) throw new McpException("The caller requires read permission for at least one integration provider.");
        return can;
    }

    public async Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permissionKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (user.Identity?.IsAuthenticated != true) return false;

        if (FuseAuthenticationClaims.IsAdministrator(user)) return true;

        var descriptor = permissionCatalogs
            .Select(c => c.TryGetPermissionDescriptor(permissionKey))
            .FirstOrDefault(d => d is not null);
        if (descriptor is null)
            throw new McpException($"The MCP tool is configured with unknown permission '{permissionKey}'.");

        var roleIds = FuseAuthenticationClaims.GetRoleIds(user);
        if (roleIds.Count == 0)
            return false;

        var roles = await roleService.GetRolesByIds(roleIds);
        return roles.IsSuccess && roles.Value!.SelectMany(r => r.Permissions)
            .Contains(permissionKey, StringComparer.OrdinalIgnoreCase);
    }
}
