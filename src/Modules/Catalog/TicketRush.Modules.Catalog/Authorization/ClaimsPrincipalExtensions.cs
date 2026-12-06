using System.Security.Claims;

using TicketRush.Modules.Identity.Contracts;

namespace TicketRush.Modules.Catalog.Authorization;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// The signed-in user's id, from the access token's <c>sub</c> claim. False for an anonymous caller, or a token
    /// whose <c>sub</c> isn't a Guid (the Api never issues one, so treat it as nobody).
    /// </summary>
    /// <remarks>
    /// <c>FindFirst(...)?.Value</c>, not <c>FindFirstValue</c>: that one is an extension method from ASP.NET Core
    /// Identity (Microsoft.Extensions.Identity.Core), and Catalog must not depend on Identity (architecture test).
    /// </remarks>
    public static bool TryGetUserId(this ClaimsPrincipal user, out Guid userId)
    {
        ArgumentNullException.ThrowIfNull(user);

        userId = Guid.Empty;
        return user.Identity?.IsAuthenticated == true
            && Guid.TryParse(user.FindFirst(AppClaims.Subject)?.Value, out userId)
            && userId != Guid.Empty;
    }
}
