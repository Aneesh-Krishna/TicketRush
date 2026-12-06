using System.Net;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.External;

using Outcomes = TicketRush.Modules.Identity.External.ExternalAuth.Outcomes;

namespace TicketRush.Modules.Identity.Features.GoogleSignIn;

/// <summary>
/// Decides what a validated Google identity means, and returns where to send the browser:
/// <list type="bullet">
/// <item>email_verified is not true: <c>?error=email_not_verified</c>. Nothing is created.</item>
/// <item>Link flow (a signed-in user started it): add the Google login to that user, <c>?linked=google</c>.</item>
/// <item>A user has this Google login (provider "google", key = sub): <c>?code=</c> for that user.</item>
/// <item>Nobody has it and no account has the email: create a user with no password, then <c>?code=</c>.</item>
/// <item>Nobody has it but a local account has the email: <c>?error=link_required</c>. Never link on email alone:
/// whoever controls the Google account would take over an account someone else created and owns.</item>
/// </list>
/// The user is found by (google, sub), never by email: an email address can change hands, Google's sub never does.
/// </summary>
internal sealed class GoogleCallbackHandler(
    IdentityDbContext db,
    AppUserManager users,
    ExternalLoginCodes codes,
    AccountAudit audit,
    TimeProvider timeProvider)
{
    private const string Provider = ExternalAuth.GoogleScheme;

    public async Task<string> HandleAsync(
        GoogleIdentity google, string? linkUserId, Uri returnUrl, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(google);

        if (string.IsNullOrEmpty(google.Subject) || google.Subject.Length > GoogleIdentity.MaxSubjectLength
            || string.IsNullOrWhiteSpace(google.Email) || google.Email.Length > AccountRules.MaxEmailLength)
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalLogin, AuditOutcome.Failure, actor: null, target: null, ipAddress, cancellationToken);
            return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.Failed);
        }

        // Google vouches for the email only when email_verified is true. Without it, anyone could create a Google
        // account with someone else's address and sign in as them.
        if (!google.EmailVerified)
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalLogin, AuditOutcome.Failure, actor: null, target: null, ipAddress, cancellationToken);
            return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.EmailNotVerified);
        }

        UserLoginInfo login = new(Provider, google.Subject, ExternalAuth.GoogleDisplayName);
        return linkUserId is null
            ? await SignInAsync(login, google.Email, returnUrl, ipAddress, cancellationToken)
            : await LinkAsync(login, linkUserId, returnUrl, ipAddress, cancellationToken);
    }

    private async Task<string> SignInAsync(
        UserLoginInfo login, string email, Uri returnUrl, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        AppUser? user = await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey);
        if (user is null)
        {
            if (await users.FindByEmailAsync(email) is { } local)
            {
                await audit.WriteAsync(IdentityAuditActions.ExternalLogin, AuditOutcome.Denied, actor: null, local.Id, ipAddress, cancellationToken);
                return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.LinkRequired);
            }

            user = await TryCreateAsync(login, email, cancellationToken)
                // Lost a race: a parallel callback for the same Google account created it first (use it), or a
                // parallel registration took the email (link required, as above).
                ?? await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey);
            if (user is null)
            {
                await audit.WriteAsync(IdentityAuditActions.ExternalLogin, AuditOutcome.Denied, actor: null, target: null, ipAddress, cancellationToken);
                return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.LinkRequired);
            }
        }

        // A locked account (too many wrong passwords) can't get in through this door either, like OTP.
        if (await users.IsLockedOutAsync(user))
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalLogin, AuditOutcome.Denied, actor: null, user.Id, ipAddress, cancellationToken);
            return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.Failed);
        }

        string code = await codes.IssueAsync(user.Id, cancellationToken);
        await audit.WriteAsync(IdentityAuditActions.ExternalLogin, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return Redirect(returnUrl, Outcomes.CodeParameter, code);
    }

    /// <summary>
    /// A new account: confirmed email (Google verified it), Customer role, the Google login, and no password. All in
    /// one transaction, so there is never a user without its login (which nobody could sign in to). Null if the email
    /// or the login was taken by a parallel request.
    /// </summary>
    private async Task<AppUser?> TryCreateAsync(UserLoginInfo login, string email, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        AppUser user = new()
        {
            Id = Guid.CreateVersion7(now),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            CreatedAt = now,
        };

        await using (IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            try
            {
                IdentityResult created = await users.CreateAsync(user);
                if (!IsDuplicate(created))
                {
                    ThrowIfFailed(created);
                    ThrowIfFailed(await users.AddToRoleAsync(user, AppRoles.Customer));

                    IdentityResult linked = await users.AddLoginAsync(user, login);
                    if (!IsDuplicate(linked))
                    {
                        ThrowIfFailed(linked);
                        await transaction.CommitAsync(cancellationToken);
                        return user;
                    }
                }
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Handled below, like a duplicate reported by Identity.
            }
        }

        // Not committed, so the transaction rolled back. Forget what this attempt added to the DbContext, or the
        // next SaveChanges (issuing the code) would try to insert it again.
        db.ChangeTracker.Clear();
        return null;
    }

    private async Task<string> LinkAsync(
        UserLoginInfo login, string linkUserId, Uri returnUrl, IPAddress? ipAddress, CancellationToken cancellationToken)
    {
        // The id came from our own data-protected state, but the user may have been deleted since.
        AppUser? user = Guid.TryParse(linkUserId, out Guid userId) ? await users.FindByIdAsync(userId.ToString("D")) : null;
        if (user is null)
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalLoginLinked, AuditOutcome.Failure, actor: null, target: null, ipAddress, cancellationToken);
            return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.Failed);
        }

        AppUser? owner = await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey);
        if (owner is not null && owner.Id == user.Id)
        {
            // Linked already: nothing to do, same answer.
            return Redirect(returnUrl, Outcomes.LinkedParameter, Provider);
        }

        // That Google account belongs to someone else, or this user already has a (different) Google account linked.
        bool hasGoogle = (await users.GetLoginsAsync(user)).Any(existing => existing.LoginProvider == Provider);
        if (owner is not null || hasGoogle || !await TryAddLoginAsync(user, login))
        {
            await audit.WriteAsync(IdentityAuditActions.ExternalLoginLinked, AuditOutcome.Denied, actor: user.Id, user.Id, ipAddress, cancellationToken);
            return Redirect(returnUrl, Outcomes.ErrorParameter, Outcomes.AlreadyLinked);
        }

        await audit.WriteAsync(IdentityAuditActions.ExternalLoginLinked, AuditOutcome.Success, actor: user.Id, user.Id, ipAddress, cancellationToken);
        return Redirect(returnUrl, Outcomes.LinkedParameter, Provider);
    }

    /// <summary>False if the login was taken meanwhile: user_logins' primary key (provider, key) is the real guarantee.</summary>
    private async Task<bool> TryAddLoginAsync(AppUser user, UserLoginInfo login)
    {
        try
        {
            IdentityResult result = await users.AddLoginAsync(user, login);
            if (IsDuplicate(result))
            {
                return false;
            }

            ThrowIfFailed(result);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private static string Redirect(Uri returnUrl, string name, string value) => ReturnUrlAllowList.WithParameter(returnUrl, name, value);

    private static bool IsDuplicate(IdentityResult result) =>
        result.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.DuplicateEmail)
            or nameof(IdentityErrorDescriber.DuplicateUserName)
            or nameof(IdentityErrorDescriber.LoginAlreadyAssociated));

    // Any other Identity failure is a bug or an infrastructure fault: a 500, not a message to the caller.
    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Google sign-in failed unexpectedly: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }
}
