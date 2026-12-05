using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Data;

namespace TicketRush.Modules.Identity.Tokens;

/// <summary>
/// The token operations several slices share: start a session (login), mint the next refresh token and an access
/// token (refresh), and revoke families (logout, reuse, password change and reset).
/// </summary>
internal sealed class SessionTokens(
    IdentityDbContext db,
    AppUserManager users,
    AccessTokenIssuer accessTokens,
    IOptions<JwtOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>Login: a new family with its first refresh token, plus an access token.</summary>
    public async Task<AuthTokensResponse> StartSessionAsync(AppUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        (RefreshToken entity, string refreshToken) = NewRefreshToken(user.Id, familyId: Guid.CreateVersion7());
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return await ResponseAsync(user, refreshToken, entity.ExpiresAt);
    }

    /// <summary>
    /// A refresh token for <paramref name="familyId"/>, not saved yet: the caller adds the entity in its own
    /// transaction and gives the string to the client.
    /// </summary>
    public (RefreshToken Entity, string Token) NewRefreshToken(Guid userId, Guid familyId)
    {
        (string token, byte[] hash) = RefreshTokenSecret.Create();
        DateTimeOffset now = timeProvider.GetUtcNow();

        RefreshToken entity = new()
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            FamilyId = familyId,
            TokenHash = hash,
            CreatedAt = now,
            ExpiresAt = now + options.Value.RefreshTokenLifetime,
        };

        return (entity, token);
    }

    /// <summary>The response body: a fresh access token (current roles) and the given refresh token.</summary>
    public async Task<AuthTokensResponse> ResponseAsync(AppUser user, string refreshToken, DateTimeOffset refreshTokenExpiresAt)
    {
        ArgumentNullException.ThrowIfNull(user);

        // Roles are read on every refresh, so a role change reaches the next access token (within 10 minutes).
        IList<string> roles = await users.GetRolesAsync(user);
        AccessToken access = accessTokens.Issue(user.Id, [.. roles], await users.IsEmailConfirmedAsync(user));

        return new AuthTokensResponse(
            access.Token,
            AuthTokensResponse.BearerTokenType,
            (int)options.Value.AccessTokenLifetime.TotalSeconds,
            refreshToken,
            refreshTokenExpiresAt);
    }

    /// <summary>Revokes every token in the family (logout, reuse). Returns how many were revoked.</summary>
    public Task<int> RevokeFamilyAsync(Guid familyId, CancellationToken cancellationToken) =>
        RevokeAsync(db.RefreshTokens.TagWith("Identity.RevokeFamily").Where(token => token.FamilyId == familyId), cancellationToken);

    /// <summary>Revokes every family the user has (password change or reset): every device must sign in again.</summary>
    public Task<int> RevokeAllAsync(Guid userId, CancellationToken cancellationToken) =>
        RevokeAsync(db.RefreshTokens.TagWith("Identity.RevokeAllFamilies").Where(token => token.UserId == userId), cancellationToken);

    // One set-based UPDATE ... SET revoked_at = now WHERE <family or user> AND revoked_at IS NULL, repeated until it
    // changes nothing. Why repeat: under READ COMMITTED a statement only sees rows committed before it started. If a
    // refresh in another transaction is rotating a token of this family right now, our UPDATE waits for that row,
    // then revokes it, but can't see the *new* token that transaction just inserted. The next pass can. (A refresh
    // that loses the other way, its UPDATE after ours, fails on xmin and is treated as reuse.) Usually 2 passes.
    private async Task<int> RevokeAsync(IQueryable<RefreshToken> tokens, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        int total = 0;
        int revoked;
        do
        {
            revoked = await tokens
                .Where(token => token.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), cancellationToken);
            total += revoked;
        }
        while (revoked > 0);

        return total;
    }
}

/// <summary>
/// What login and refresh return. <paramref name="ExpiresIn"/> is in seconds (OAuth 2.0's <c>expires_in</c>), so a
/// client can schedule its refresh without parsing the JWT or trusting its own clock.
/// </summary>
internal sealed record AuthTokensResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt)
{
    public const string BearerTokenType = "Bearer";
}
