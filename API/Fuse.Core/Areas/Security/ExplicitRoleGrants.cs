using System.Security.Claims;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.Security;

public static class ExplicitRoleGrants
{
    public static Func<string, bool> For(ClaimsPrincipal? user, SecurityContext security, bool requireAllRoles = false)
    {
        if (user?.Identity?.IsAuthenticated != true) return _ => false;
        if (FuseAuthenticationClaims.IsAdministrator(user)) return _ => true;

        var roleIds = FuseAuthenticationClaims.GetRoleIds(user);
        var roles = security.Roles.Where(role => roleIds.Contains(role.Id)).ToArray();
        // MCP requires every assigned role to resolve, as in FuseRoleService.GetRolesByIds.
        if (requireAllRoles && roles.Length != roleIds.Count) return _ => false;

        return key => roles.Any(role => role.Permissions.Contains(key, StringComparer.OrdinalIgnoreCase));
    }
}
