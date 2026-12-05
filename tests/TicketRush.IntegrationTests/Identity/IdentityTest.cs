using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

using Npgsql;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.BuildingBlocks.Email;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests.Identity;

/// <summary>
/// Base for the account tests: calls the Identity endpoints the way a client would, reads the emails the Api "sent",
/// and checks the database and the audit log as the app role. The auth rate limit (5 a minute per IP) is raised for
/// these classes, because one scenario can take a dozen requests; RateLimitingTests covers the limit itself.
/// </summary>
public abstract class IdentityTest(PostgresFixture postgres)
    : IntegrationTest(postgres, new Dictionary<string, string?> { ["RateLimiting:AuthPermitLimit"] = "1000" })
{
    public const string Password = "correct horse battery staple";
    public const string NewPassword = "a different long passphrase";

    private const string BasePath = "/api/v1/identity";

    private HttpClient? _client;

    protected PostgresFixture Postgres { get; } = postgres;

    protected HttpClient Client => _client ??= Factory.CreateClient();

    protected InMemoryEmailSender Emails => Factory.Emails;

    public override async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await base.DisposeAsync();
    }

    // ---- The endpoints. Each returns the raw response; dispose it. ----

    protected Task<HttpResponseMessage> RegisterAsync(string email, string password = Password) =>
        PostAsync("register", new { email, password });

    protected Task<HttpResponseMessage> ConfirmEmailAsync(Guid userId, string token) =>
        PostAsync("confirm-email", new { userId, token });

    protected Task<HttpResponseMessage> ResendConfirmationAsync(string email) =>
        PostAsync("resend-confirmation", new { email });

    protected Task<HttpResponseMessage> LoginAsync(string email, string password = Password) =>
        PostAsync("login", new { email, password });

    protected Task<HttpResponseMessage> ForgotPasswordAsync(string email) =>
        PostAsync("forgot-password", new { email });

    protected Task<HttpResponseMessage> ResetPasswordAsync(Guid userId, string token, string newPassword = NewPassword) =>
        PostAsync("reset-password", new { userId, token, newPassword });

    /// <summary>Any JSON body (or raw string) to an Identity endpoint, for invalid-input tests.</summary>
    protected async Task<HttpResponseMessage> PostAsync(string endpoint, object body)
    {
        Uri uri = new($"{BasePath}/{endpoint}", UriKind.Relative);
        return body is string raw
            ? await Client.PostAsync(uri, new StringContent(raw, System.Text.Encoding.UTF8, "application/json"), CancellationToken)
            : await Client.PostAsJsonAsync(uri, body, CancellationToken);
    }

    protected static async Task<HttpStatusCode> StatusOf(Task<HttpResponseMessage> request)
    {
        using HttpResponseMessage response = await request;
        return response.StatusCode;
    }

    // ---- Scenarios ----

    /// <summary>Registers and returns the user id and Base64Url token from the confirmation email.</summary>
    protected async Task<(Guid UserId, string Token)> RegisterUnconfirmedAsync(string email)
    {
        (await StatusOf(RegisterAsync(email))).ShouldBe(HttpStatusCode.Accepted);
        return InMemoryEmailSender.TokenLinkIn(LastEmailTo(email));
    }

    /// <summary>A user who can sign in with <see cref="Password"/>.</summary>
    protected async Task<Guid> RegisterConfirmedAsync(string email)
    {
        (Guid userId, string token) = await RegisterUnconfirmedAsync(email);
        (await StatusOf(ConfirmEmailAsync(userId, token))).ShouldBe(HttpStatusCode.NoContent);
        return userId;
    }

    protected EmailMessage LastEmailTo(string email)
    {
        IReadOnlyList<EmailMessage> sent = Emails.SentTo(email);
        sent.ShouldNotBeEmpty($"no email was sent to {email}");
        return sent[^1];
    }

    // ---- Assertions on responses ----

    /// <summary>
    /// The ProblemDetails body without the per-request ids (traceId, correlationId), so two responses can be
    /// compared byte for byte: "identical" means a client can't tell them apart.
    /// </summary>
    protected static async Task<string> ComparableBodyAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync(CancellationToken);
        if (string.IsNullOrEmpty(body))
        {
            return "";
        }

        JsonObject json = JsonNode.Parse(body)!.AsObject();
        json.Remove("traceId");
        json.Remove("correlationId");
        return json.ToJsonString();
    }

    protected static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        JsonNode? json = JsonNode.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        return json?["code"]?.GetValue<string>();
    }

    // ---- The database, as the app role ----

    protected async Task<long> AuditCountAsync(string action, AuditOutcome outcome, Guid? target = null)
    {
        const string sql = "SELECT count(*) FROM audit.audit_log WHERE action = @action AND outcome = @outcome";
        return target is { } userId
            ? await ScalarAsync<long>(sql + " AND target = @target", ("action", action), ("outcome", outcome.ToString()), ("target", $"user:{userId:D}"))
            : await ScalarAsync<long>(sql, ("action", action), ("outcome", outcome.ToString()));
    }

    protected async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = await PostgresFixture.OpenConnectionAsync(Postgres.ConnectionString, CancellationToken);
        await using NpgsqlCommand command = new(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
