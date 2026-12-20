using System.Security.Claims;

namespace Fuse.Core.Areas.Security;

public static class FuseAuthenticationClaims
{
    public const string RoleId = "role_id";
    public const string IsAdmin = "is_admin";
    public const string ApiKeyAuthenticationType = "ApiKey";
    public const string UserAuthenticationType = "User";

    public static bool IsAdministrator(ClaimsPrincipal? user) =>
        string.Equals(user?.FindFirst(IsAdmin)?.Value, bool.TrueString, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<Guid> GetRoleIds(ClaimsPrincipal? user) =>
        user?.FindAll(RoleId)
            .Select(claim => Guid.TryParse(claim.Value, out var id) ? id : (Guid?)null)
            .OfType<Guid>().Distinct().ToList() ?? [];
}
