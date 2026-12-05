namespace TicketRush.Modules.Identity.Contracts;

/// <summary>
/// Authorization policy names, registered by the Identity module. Endpoints use them with
/// <c>.RequireAuthorization(AppPolicies.Organizer)</c> rather than checking roles themselves, so the rule for
/// "who counts as an organizer" lives in one place.
/// </summary>
public static class AppPolicies
{
    /// <summary>Signed in with the Organizer or the Admin role (an admin can do anything an organizer can).</summary>
    public const string Organizer = "Organizer";

    /// <summary>Signed in with the Admin role.</summary>
    public const string Admin = "Admin";
}
