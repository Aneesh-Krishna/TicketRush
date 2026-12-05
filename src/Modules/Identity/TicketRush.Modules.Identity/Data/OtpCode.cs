namespace TicketRush.Modules.Identity.Data;

/// <summary>
/// A one-time sign-in code, emailed to the user. At most one per user (unique <see cref="UserId"/>): a new request
/// deletes the old row and inserts a new one, so a superseded code can never match again.
/// Only <see cref="CodeHash"/> is stored: HMAC-SHA256 of the code keyed with a secret pepper (see OtpCodeHasher).
/// </summary>
internal sealed class OtpCode
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    /// <summary>HMAC-SHA256(pepper, code): 32 bytes.</summary>
    public required byte[] CodeHash { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>The code works while now &lt; ExpiresAt (5 minutes after it was issued).</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Verification attempts so far, right or wrong. Once it reaches the maximum (5) the code is dead.</summary>
    public int Attempts { get; init; }

    /// <summary>Set by the one successful verification; a used code never works again.</summary>
    public DateTimeOffset? ConsumedAt { get; init; }
}
