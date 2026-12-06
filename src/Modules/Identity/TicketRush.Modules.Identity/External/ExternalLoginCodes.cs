using Microsoft.EntityFrameworkCore;

using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.External;

/// <summary>
/// Issues and redeems the one-time codes that hand a Google sign-in to the web app (<see cref="ExternalLoginCode"/>).
/// A code is 32 random bytes (Base64Url, the same shape as a refresh token, so <see cref="RefreshTokenSecret"/> makes
/// it), lives 60 seconds and works once. Only its SHA-256 is stored: 256 random bits can't be brute-forced, so a fast
/// unsalted hash is enough, as for refresh tokens.
/// </summary>
internal sealed class ExternalLoginCodes(IdentityDbContext db, TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>Longest code we accept (32 bytes encode to 43 characters).</summary>
    public const int MaxCodeLength = RefreshTokenSecret.MaxEncodedLength;

    /// <summary>A new code for <paramref name="userId"/>. Also deletes the user's used and expired codes.</summary>
    public async Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        await db.ExternalLoginCodes.TagWith("Identity.ExternalCallback")
            .Where(code => code.UserId == userId && (code.ConsumedAt != null || code.ExpiresAt <= now))
            .ExecuteDeleteAsync(cancellationToken);

        (string code, byte[] hash) = RefreshTokenSecret.Create();
        db.ExternalLoginCodes.Add(new ExternalLoginCode
        {
            Id = Guid.CreateVersion7(now),
            UserId = userId,
            CodeHash = hash,
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        });
        await db.SaveChangesAsync(cancellationToken);

        return code;
    }

    /// <summary>
    /// The user the code was issued to, or null if it is unknown, malformed, expired or already used. Single use is
    /// enforced in the UPDATE's WHERE clause (<c>consumed_at IS NULL AND expires_at &gt; now</c>): if two requests
    /// race with the same code, Postgres's row lock lets exactly one of them update the row.
    /// </summary>
    public async Task<Guid?> RedeemAsync(string code, CancellationToken cancellationToken)
    {
        const string tag = "Identity.ExternalExchange";
        if (RefreshTokenSecret.TryHash(code) is not { } hash)
        {
            return null;
        }

        ExternalLoginCode? row = await db.ExternalLoginCodes.TagWith(tag).AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.CodeHash == hash, cancellationToken);
        if (row is null)
        {
            return null;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        int consumed = await db.ExternalLoginCodes.TagWith(tag)
            .Where(candidate => candidate.Id == row.Id && candidate.ConsumedAt == null && candidate.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.ConsumedAt, now), cancellationToken);

        return consumed == 1 ? row.UserId : null;
    }
}
