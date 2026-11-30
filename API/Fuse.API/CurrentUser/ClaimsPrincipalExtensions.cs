using System.Security.Claims;
using Fuse.Core.Areas.Security;
using Fuse.API.Middleware;

namespace Fuse.API.CurrentUser;

public static class ClaimsPrincipalExtensions
{
    public static bool IsLoggedIn(this ClaimsPrincipal? principal) =>
        principal?.Identity?.IsAuthenticated == true;

    public static bool IsAdmin(this ClaimsPrincipal? principal) =>
        FuseAuthenticationClaims.IsAdministrator(principal);

    public static Guid? GetPrincipalId(this ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var id) ? id : null;
    }

    public static string? GetUsername(this ClaimsPrincipal? principal)
    {
        var name = principal?.FindFirst(ClaimTypes.Name)?.Value;
        return name;
    }

    public static IReadOnlyList<Guid> GetRoleIds(this ClaimsPrincipal? principal) =>
        FuseAuthenticationClaims.GetRoleIds(principal);

    public static bool IsUserAuth(this ClaimsPrincipal? principal) =>
        string.Equals(
            principal?.Identity?.AuthenticationType,
            AuthenticationMiddleware.UserAuthType,
            StringComparison.OrdinalIgnoreCase);

    public static bool IsApiKeyAuth(this ClaimsPrincipal? principal) =>
        string.Equals(
            principal?.Identity?.AuthenticationType,
            AuthenticationMiddleware.ApiKeyAuthType,
            StringComparison.OrdinalIgnoreCase);
}
