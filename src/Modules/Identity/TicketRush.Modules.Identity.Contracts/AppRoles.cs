namespace TicketRush.Modules.Identity.Contracts;

/// <summary>
/// The application's roles. Seeded by the Identity migration (so they exist before the Api starts); every new
/// account gets <see cref="Customer"/>. Public so other modules can name them without magic strings.
/// </summary>
public static class AppRoles
{
    /// <summary>Buys tickets. Every registered user.</summary>
    public const string Customer = "Customer";

    /// <summary>Creates and manages events (Catalog).</summary>
    public const string Organizer = "Organizer";

    /// <summary>Runs the platform. The first one is bootstrapped by the migrator from secret configuration.</summary>
    public const string Admin = "Admin";

    public static IReadOnlyList<string> All { get; } = [Customer, Organizer, Admin];
}
