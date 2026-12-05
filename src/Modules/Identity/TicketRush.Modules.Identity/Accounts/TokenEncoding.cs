using System.Text;

using Microsoft.AspNetCore.WebUtilities;

namespace TicketRush.Modules.Identity.Accounts;

/// <summary>
/// Identity's tokens are standard Base64, whose <c>+</c>, <c>/</c> and <c>=</c> get mangled in URLs (a <c>+</c> in a
/// query string is read back as a space). Tokens travel in links as Base64Url of their UTF-8 bytes instead, and are
/// decoded at the API boundary before Identity sees them.
/// </summary>
internal static class TokenEncoding
{
    public static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    /// <summary>The original token, or null if <paramref name="encoded"/> isn't Base64Url (then it can't be ours).</summary>
    public static string? TryDecode(string encoded)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
