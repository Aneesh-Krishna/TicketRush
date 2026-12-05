using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Seeding;

/// <summary>
/// Who the first admin is (section "Identity:BootstrapAdmin"). Locally the AppHost passes both from Aspire parameters;
/// the password is a secret parameter kept in the AppHost's user secrets. Leave both empty to skip bootstrapping.
/// </summary>
internal sealed class BootstrapAdminOptions
{
    public const string SectionName = "Identity:BootstrapAdmin";

    public string? Email { get; init; }

    public string? Password { get; init; }
}

/// <summary>
/// Run by TicketRush.MigrationService after the migrations. Makes sure the system has an admin, without anyone having
/// to edit the database by hand:
/// <list type="number">
/// <item>Any admin already exists: does nothing. This is bootstrap only; later admins are appointed by admins, and
/// changing the setting can never quietly create a second one.</item>
/// <item>No account for the configured email: creates it (email confirmed, configured password) as Admin.</item>
/// <item>A confirmed account for the email: adds the Admin role (its password is left alone).</item>
/// <item>An unconfirmed account for the email: refuses and logs a warning. Anyone can register any address, so an
/// unconfirmed account may belong to an attacker who registered the admin's email first.</item>
/// </list>
/// </summary>
internal sealed partial class BootstrapAdminSeeder : IModuleSeeder
{
    public string Name => "Identity: bootstrap admin";

    public async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        IServiceProvider provider = scope.ServiceProvider;
        BootstrapAdminOptions settings = provider.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value;
        AppUserManager users = provider.GetRequiredService<AppUserManager>();
        ILogger logger = provider.GetRequiredService<ILogger<BootstrapAdminSeeder>>();

        if (string.IsNullOrWhiteSpace(settings.Email) || string.IsNullOrEmpty(settings.Password))
        {
            LogNotConfigured(logger);
            return;
        }

        if ((await users.GetUsersInRoleAsync(AppRoles.Admin)).Count > 0)
        {
            LogAdminExists(logger);
            return;
        }

        AppUser? user = await users.FindByEmailAsync(settings.Email);
        if (user is null)
        {
            DateTimeOffset now = provider.GetRequiredService<TimeProvider>().GetUtcNow();
            user = new AppUser
            {
                Id = Guid.CreateVersion7(now),
                UserName = settings.Email,
                Email = settings.Email,
                EmailConfirmed = true, // the operator chose this address; there's nobody to click a link
                CreatedAt = now,
            };
            ThrowIfFailed(await users.CreateAsync(user, settings.Password), "create the bootstrap admin");
        }
        else if (!user.EmailConfirmed)
        {
            LogUnconfirmedAccount(logger, user.Id);
            return;
        }

        ThrowIfFailed(await users.AddToRoleAsync(user, AppRoles.Admin), "add the Admin role");

        await provider.GetRequiredService<AccountAudit>().WriteAsync(
            IdentityAuditActions.AdminBootstrapped, AuditOutcome.Success, actor: null, user.Id, ipAddress: null, cancellationToken);
        LogBootstrapped(logger, user.Id);
    }

    // A failure here (e.g. a password that breaks the rules) stops the migrator, so the Api doesn't start without its admin.
    private static void ThrowIfFailed(IdentityResult result, string step)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not {step}: {string.Join(" ", result.Errors.Select(error => error.Description))}");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No bootstrap admin configured (Identity:BootstrapAdmin); skipped")]
    private static partial void LogNotConfigured(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "An admin already exists; bootstrap skipped")]
    private static partial void LogAdminExists(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The bootstrap admin email belongs to unconfirmed account {UserId}; not promoting it. Confirm the email or delete the account, then restart.")]
    private static partial void LogUnconfirmedAccount(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bootstrapped admin {UserId}")]
    private static partial void LogBootstrapped(ILogger logger, Guid userId);
}
