using System.Collections.Concurrent;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.WebUtilities;

using TicketRush.BuildingBlocks.Email;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// The test double for <see cref="IEmailSender"/>: keeps every message in memory instead of sending it, so tests can
/// read the links in account emails. Registered by <see cref="TicketRushApiFactory"/> for every test, so no test ever
/// talks to an SMTP server.
/// </summary>
public sealed partial class InMemoryEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyList<EmailMessage> Messages => [.. _messages];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> SentTo(string address) =>
        Messages.Where(message => string.Equals(message.To, address, StringComparison.OrdinalIgnoreCase)).ToArray();

    /// <summary>The (only) link in a message.</summary>
    public static Uri LinkIn(EmailMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new Uri(LinkPattern().Matches(message.TextBody).ShouldHaveSingleItem().Value);
    }

    /// <summary>The <c>userId</c> and <c>token</c> query values of the (only) link in a message.</summary>
    public static (Guid UserId, string Token) TokenLinkIn(EmailMessage message)
    {
        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> query = QueryHelpers.ParseQuery(LinkIn(message).Query);
        return (Guid.Parse(query["userId"].ToString()), query["token"].ToString());
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();
}
