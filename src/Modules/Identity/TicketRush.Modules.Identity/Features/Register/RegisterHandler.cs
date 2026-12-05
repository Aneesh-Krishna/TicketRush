using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

using TicketRush.BuildingBlocks.Email;
using TicketRush.BuildingBlocks.Results;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Features.Register;

/// <summary>
/// Creates an unconfirmed account with the Customer role and emails a confirmation link. If the email already has an
/// account, emails that address instead and reports the same success, so this endpoint can't be used to find out
/// who has an account (OWASP: user enumeration).
/// </summary>
internal sealed class RegisterHandler(
    AppUserManager users,
    IdentityDbContext dbContext,
    AccountEmails emails,
    IEmailSender emailSender,
    PasswordTimingEqualizer timing,
    TimeProvider timeProvider)
{
    public async Task<Result> HandleAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        // 1. Password rules before anything looks at the email: a weak password gets the same 400 whether or not
        //    the email is taken. (After the lookup, the 400 would only ever appear for new emails.)
        IdentityResult passwordCheck = await CheckPasswordRulesAsync(request.Password);
        if (!passwordCheck.Succeeded)
        {
            return AccountErrors.WeakPassword(passwordCheck);
        }

        // 2. Taken: tell the owner, not the caller. Hash anyway so both paths cost the same time.
        AppUser? existing = await users.FindByEmailAsync(request.Email);
        if (existing is not null)
        {
            timing.HashAndDiscard(request.Password);
            await emailSender.SendAsync(emails.AlreadyRegistered(existing.Email!), cancellationToken);
            return Result.Success();
        }

        // 3. New account. User and role in one transaction: never an account without its role.
        DateTimeOffset now = timeProvider.GetUtcNow();
        AppUser user = new()
        {
            Id = Guid.CreateVersion7(now),
            UserName = request.Email,
            Email = request.Email,
            CreatedAt = now,
        };

        if (!await TryCreateAsync(user, request.Password, cancellationToken))
        {
            // Lost a race with a parallel registration for the same email: it's a duplicate after all.
            await emailSender.SendAsync(emails.AlreadyRegistered(request.Email), cancellationToken);
            return Result.Success();
        }

        string token = await users.GenerateEmailConfirmationTokenAsync(user);
        await emailSender.SendAsync(emails.ConfirmEmail(user.Email!, user.Id, TokenEncoding.Encode(token)), cancellationToken);
        return Result.Success();
    }

    private async Task<IdentityResult> CheckPasswordRulesAsync(string password)
    {
        List<IdentityError> errors = [];
        foreach (IPasswordValidator<AppUser> validator in users.PasswordValidators)
        {
            IdentityResult result = await validator.ValidateAsync(users, new AppUser(), password);
            errors.AddRange(result.Errors);
        }

        return errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]);
    }

    /// <summary>False if the email turned out to be taken (the unique index caught a concurrent registration).</summary>
    private async Task<bool> TryCreateAsync(AppUser user, string password, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            IdentityResult created = await users.CreateAsync(user, password);
            if (IsDuplicate(created))
            {
                return false;
            }

            ThrowIfFailed(created);
            ThrowIfFailed(await users.AddToRoleAsync(user, AppRoles.Customer));

            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    private static bool IsDuplicate(IdentityResult result) =>
        result.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName));

    // Input was validated (shape) and the password rules already passed, so any other failure is a bug or an
    // infrastructure fault: a 500, not a message to the caller.
    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Registration failed unexpectedly: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }
}
