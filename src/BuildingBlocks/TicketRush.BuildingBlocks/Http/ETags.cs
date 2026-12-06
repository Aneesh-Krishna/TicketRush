using System.Globalization;

using Microsoft.Net.Http.Headers;

using TicketRush.BuildingBlocks.Results;

namespace TicketRush.BuildingBlocks.Http;

/// <summary>
/// Optimistic concurrency over HTTP (RFC 9110 section 13.1.1). A GET returns the resource's version as a strong
/// <c>ETag</c>; a client that changes the resource sends it back in <c>If-Match</c>. If someone changed the resource
/// in between, the versions differ and the write is refused with 412, instead of silently overwriting the other
/// change (the "lost update").
/// <para>
/// The version is a row version: Postgres's <c>xmin</c> for EF Core entities (a <c>uint</c>). The ETag is that number
/// in quotes, e.g. <c>"8312"</c>. It is opaque to clients: they echo it, never parse it.
/// </para>
/// </summary>
public static class ETags
{
    public static readonly Error PreconditionRequired = Error.PreconditionRequired(
        "concurrency.if_match_required",
        "Send the resource's current ETag in an If-Match header (GET it first). '*' is not accepted.");

    public static readonly Error VersionMismatch = Error.PreconditionFailed(
        "concurrency.version_mismatch",
        "The resource changed since you read it. GET it again and reapply your change.");

    /// <summary>The strong ETag for <paramref name="version"/>, quotes included: <c>"8312"</c>.</summary>
    public static string For(uint version) => $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";

    /// <summary>
    /// Checks an <c>If-Match</c> header value against the resource's current version. Null means the write may go
    /// ahead. Otherwise:
    /// <list type="bullet">
    /// <item><see cref="PreconditionRequired"/> (428): no header, or <c>*</c>. <c>*</c> means "whatever the current
    /// version is", which is exactly the blind overwrite this check exists to stop;</item>
    /// <item><see cref="VersionMismatch"/> (412): no listed ETag is the current one. Weak ETags (<c>W/"..."</c>)
    /// never match (If-Match uses strong comparison), and neither does a value that doesn't parse.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// Call it only after the caller is known to be allowed to see the resource. Run before the ownership check,
    /// 412/428 versus 404 would tell a stranger that the resource exists.
    /// </remarks>
    public static Error? CheckIfMatch(string? ifMatch, uint currentVersion)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return PreconditionRequired;
        }

        if (!EntityTagHeaderValue.TryParseStrictList([ifMatch], out IList<EntityTagHeaderValue>? tags))
        {
            return VersionMismatch;
        }

        if (tags.Any(tag => tag.Equals(EntityTagHeaderValue.Any)))
        {
            return PreconditionRequired;
        }

        string current = For(currentVersion);
        bool matches = tags.Any(tag => !tag.IsWeak && string.Equals(tag.Tag.Value, current, StringComparison.Ordinal));
        return matches ? null : VersionMismatch;
    }
}
