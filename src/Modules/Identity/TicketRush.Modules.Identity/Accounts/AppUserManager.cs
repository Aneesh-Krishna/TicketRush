using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// Identity's <see cref="UserManager{TUser}"/>, with lockout on the app's <see cref="TimeProvider"/>.
/// The stock <see cref="UserManager{TUser}.AccessFailedAsync"/> and <see cref="UserManager{TUser}.IsLockedOutAsync"/>
/// read <c>DateTimeOffset.UtcNow</c> directly, so a lockout could not be tested without waiting 15 real minutes, and
/// lockout would run on a different clock from everything else that expires. These two overrides do exactly what the
/// originals do (same store calls, same order), with the clock swapped.
/// Registered with <c>AddUserManager&lt;AppUserManager&gt;()</c>, so <c>UserManager&lt;AppUser&gt;</c> resolves to it too.
/// </summary>
internal sealed class AppUserManager(
    IUserStore<AppUser> store,
    IOptions<IdentityOptions> optionsAccessor,
    IPasswordHasher<AppUser> passwordHasher,
    IEnumerable<IUserValidator<AppUser>> userValidators,
    IEnumerable<IPasswordValidator<AppUser>> passwordValidators,
    ILookupNormalizer keyNormalizer,
    IdentityErrorDescriber errors,
    IServiceProvider services,
    ILogger<UserManager<AppUser>> logger,
    TimeProvider timeProvider)
    : UserManager<AppUser>(store, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, logger)
{
    public override async Task<bool> IsLockedOutAsync(AppUser user)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        IUserLockoutStore<AppUser> lockoutStore = LockoutStore();

        if (!await lockoutStore.GetLockoutEnabledAsync(user, CancellationToken))
        {
            return false;
        }

        DateTimeOffset? lockoutEnd = await lockoutStore.GetLockoutEndDateAsync(user, CancellationToken);
        return lockoutEnd >= timeProvider.GetUtcNow();
    }

    /// <summary>
    /// Counts a failed sign-in. On the <see cref="LockoutOptions.MaxFailedAccessAttempts"/>th failure in a row, locks
    /// the account for <see cref="LockoutOptions.DefaultLockoutTimeSpan"/> and starts the count again.
    /// </summary>
    public override async Task<IdentityResult> AccessFailedAsync(AppUser user)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(user);
        IUserLockoutStore<AppUser> lockoutStore = LockoutStore();

        int failedCount = await lockoutStore.IncrementAccessFailedCountAsync(user, CancellationToken);
        if (failedCount < Options.Lockout.MaxFailedAccessAttempts)
        {
            return await UpdateUserAsync(user);
        }

        await lockoutStore.SetLockoutEndDateAsync(user, timeProvider.GetUtcNow().Add(Options.Lockout.DefaultLockoutTimeSpan), CancellationToken);
        await lockoutStore.ResetAccessFailedCountAsync(user, CancellationToken);
        return await UpdateUserAsync(user);
    }

    private IUserLockoutStore<AppUser> LockoutStore() =>
        Store as IUserLockoutStore<AppUser>
        ?? throw new NotSupportedException("The user store does not support lockout.");
}
