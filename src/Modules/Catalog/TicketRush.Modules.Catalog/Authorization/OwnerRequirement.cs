using Microsoft.AspNetCore.Authorization;

namespace TicketRush.Modules.Catalog.Authorization;

/// <summary>
/// "The caller owns this resource." A resource-based requirement: it can only be decided with the resource in hand,
/// so it is checked in the handler after loading (<c>IAuthorizationService.AuthorizeAsync(user, evt, OwnerRequirement.Instance)</c>),
/// not by endpoint metadata, which runs before anything is loaded.
/// </summary>
internal sealed class OwnerRequirement : IAuthorizationRequirement
{
    public static readonly OwnerRequirement Instance = new();

    private OwnerRequirement()
    {
    }
}
