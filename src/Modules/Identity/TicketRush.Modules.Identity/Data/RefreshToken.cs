namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// One refresh token. Only its SHA-256 hash is stored: a leaked table (backup, SQL injection elsewhere, a curious
/// DBA) gives nobody a usable token.
/// <para>
/// <b>Family.</b> Login starts a family; every refresh consumes the current token and adds the next one to the same
/// family (<see cref="ReplacedBy"/> links them). At most one token per family is usable at a time. If a consumed or
/// revoked token is presented again, someone kept a copy: the whole family is revoked, which logs out both the thief
/// and the real user (who simply signs in again).
/// </para>
/// </summary>
internal sealed class RefreshToken
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public Guid FamilyId { get; init; }

    /// <summary>SHA-256 of the 32 random token bytes (32 bytes). Unique: lookups go through this index.</summary>
    public required byte[] TokenHash { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When it was exchanged for the next token. Set once; a second use is reuse.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>When its family was revoked (logout, reuse, password change or reset).</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>The token issued when this one was consumed.</summary>
    public Guid? ReplacedBy { get; set; }

    /// <summary>
    /// Postgres's xmin system column (the id of the transaction that last wrote the row) as an optimistic
    /// concurrency token. EF Core adds <c>AND xmin = @original</c> to every UPDATE of this row; if another
    /// transaction changed the row first, no row matches and SaveChanges throws DbUpdateConcurrencyException.
    /// </summary>
    public uint Version { get; init; }
}
