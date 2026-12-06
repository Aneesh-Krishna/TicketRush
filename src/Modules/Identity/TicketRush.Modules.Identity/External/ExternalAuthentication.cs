using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using TicketRush.BuildingBlocks.Auditing;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity.External;

/// <summary>Names shared by the external sign-in pieces.</summary>
internal static class ExternalAuth
{
    /// <summary>The OpenID Connect handler for Google. Also the <c>login_provider</c> stored in user_logins.</summary>
    public const string GoogleScheme = "google";

    public const string GoogleDisplayName = "Google";

    /// <summary>
    /// The short-lived cookie the OIDC handler signs the Google identity into. It only carries that identity from
    /// /signin-oidc to the callback endpoint: it is never accepted as proof of who a caller is anywhere else.
    /// </summary>
    public const string ExternalScheme = "External";

    public const string ExternalCookieName = "__Host-external";

    public static readonly TimeSpan ExternalCookieLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Where Google sends the browser back with the authorization code (registered in the Google console).</summary>
    public const string CallbackPath = "/signin-oidc";

    /// <summary>Where the OIDC handler redirects after it validated the ID token and set the External cookie.</summary>
    public const string CompletionPath = "/api/v1/identity/external/google/callback";

    /// <summary>AuthenticationProperties item: the allow-listed URL to send the browser back to.</summary>
    public const string ReturnUrlItem = "returnUrl";

    /// <summary>AuthenticationProperties item: the signed-in user who asked to link Google (link flow only).</summary>
    public const string LinkUserIdItem = "linkUserId";

    /// <summary>
    /// Clock difference allowed for the ID token's exp/nbf. A bit more than our own tokens' 30 seconds: this is
    /// someone else's clock.
    /// </summary>
    public static readonly TimeSpan IdTokenClockSkew = TimeSpan.FromMinutes(1);

    /// <summary>Google signs ID tokens with RS256 only. Anything else (none, HS256 with a public key...) is refused.</summary>
    public static readonly string[] IdTokenAlgorithms = [SecurityAlgorithms.RsaSha256];

    /// <summary>Query parameter values the callback sends back to the web app.</summary>
    public static class Outcomes
    {
        public const string CodeParameter = "code";
        public const string ErrorParameter = "error";
        public const string LinkedParameter = "linked";

        /// <summary>The Google sign-in failed (cancelled, bad token, lost state). Nothing was created.</summary>
        public const string Failed = "external_login_failed";

        /// <summary>Google didn't vouch for the email (email_verified is not true).</summary>
        public const string EmailNotVerified = "email_not_verified";

        /// <summary>A local account has this email. Sign in to it, then link Google from the profile page.</summary>
        public const string LinkRequired = "link_required";

        /// <summary>Link flow: this Google account already belongs to another TicketRush user.</summary>
        public const string AlreadyLinked = "already_linked";
    }

    /// <summary>
    /// The cookie scheme, the Google OIDC handler and their settings. The OIDC options themselves are in
    /// <see cref="GoogleOpenIdConnectSetup"/> (they need the app's clock and the bound settings).
    /// </summary>
    public static IServiceCollection AddExternalAuthentication(this IServiceCollection services)
    {
        services.AddOptions<GoogleSignInOptions>()
            .BindConfiguration(GoogleSignInOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GoogleSignInOptions>, GoogleSignInOptionsValidator>();
        services.AddSingleton<ReturnUrlAllowList>();

        services.AddAuthentication()
            .AddCookie(ExternalScheme, options =>
            {
                options.Cookie.Name = ExternalCookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;

                // Lax: the cookie is set on /signin-oidc (a top-level GET from Google) and must come back on the
                // redirect to the callback, which is a top-level navigation too. Strict would drop it.
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = ExternalCookieLifetime;
                options.SlidingExpiration = false;

                // Never a redirect to a login page: this scheme is only read, never challenged.
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(GoogleScheme, GoogleDisplayName, _ => { });

        services.AddSingleton<IConfigureOptions<OpenIdConnectOptions>, GoogleOpenIdConnectSetup>();
        return services;
    }
}

/// <summary>
/// The Google OpenID Connect handler, configured by hand (generic AddOpenIdConnect, not AddGoogle) so every part of
/// the flow is visible: authorization code + PKCE, state, nonce, and full validation of the ID token.
/// </summary>
internal sealed partial class GoogleOpenIdConnectSetup(IOptions<GoogleSignInOptions> google, TimeProvider timeProvider)
    : IConfigureNamedOptions<OpenIdConnectOptions>
{
    public const string GoogleAuthority = "https://accounts.google.com";

    public void Configure(string? name, OpenIdConnectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (name != ExternalAuth.GoogleScheme)
        {
            return;
        }

        GoogleSignInOptions settings = google.Value;

        // Discovery: issuer, endpoints and the JWKS (signing keys) come from Google's metadata document. The
        // MetadataAddress override exists for the fake issuer in tests only (GoogleSignInOptionsValidator).
        options.Authority = GoogleAuthority;
        if (settings.MetadataAddress is { } metadata)
        {
            options.MetadataAddress = metadata.ToString();
        }

        options.ClientId = settings.ClientId;
        options.ClientSecret = settings.ClientSecret;

        // Authorization code flow with PKCE. The code comes back in the query string (a top-level GET), so the
        // correlation and nonce cookies, and our Lax External cookie, all come along.
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.UsePkce = true;
        options.CallbackPath = ExternalAuth.CallbackPath;

        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("email");
        options.Scope.Add("profile");

        // Keep the raw claim names (sub, email, email_verified). Don't keep Google's tokens: we issue our own,
        // and a Google access token is never proof of identity to our API.
        options.MapInboundClaims = false;
        options.SaveTokens = false;
        options.GetClaimsFromUserInfoEndpoint = false;

        // The validated identity goes into the 5-minute External cookie, read once by the callback endpoint.
        options.SignInScheme = ExternalAuth.ExternalScheme;

        // No library name/version query parameters on the requests to Google.
        options.DisableTelemetry = true;

        // The ID token: Google's signing keys (from JWKS), issuer, audience = our client id, and lifetime. The
        // handler also checks the nonce (against the nonce cookie) and, with PKCE, the code is useless without the
        // verifier only this server holds.
        TokenValidationParameters validation = options.TokenValidationParameters;
        validation.ValidAlgorithms = ExternalAuth.IdTokenAlgorithms;
        validation.ValidateIssuer = true;
        validation.ValidateAudience = true;
        validation.ValidateIssuerSigningKey = true;
        validation.RequireSignedTokens = true;
        validation.ValidateLifetime = true;
        validation.RequireExpirationTime = true;
        validation.ClockSkew = ExternalAuth.IdTokenClockSkew;
        validation.NameClaimType = "sub";

        // Lifetime on the app's clock, like our own tokens (tests move a fake clock instead of sleeping).
        validation.LifetimeValidator = (notBefore, expires, _, parameters) =>
            JwtBearerSetup.IsWithinLifetime(notBefore, expires, timeProvider.GetUtcNow().UtcDateTime, parameters.ClockSkew);

        options.Events = new OpenIdConnectEvents { OnRemoteFailure = OnRemoteFailureAsync };
    }

    public void Configure(OpenIdConnectOptions options) => Configure(ExternalAuth.GoogleScheme, options);

    /// <summary>
    /// Any failure at /signin-oidc: bad or missing state, missing correlation cookie, wrong nonce, a token that fails
    /// validation, a code the token endpoint refused, or the user cancelling at Google. Nothing is created. The
    /// browser goes back to the web app with <c>?error=external_login_failed</c> when the (data-protected, so
    /// trustworthy) state named an allowed return URL; otherwise it gets a 400. The reason is logged, never shown.
    /// </summary>
    internal static async Task OnRemoteFailureAsync(RemoteFailureContext context)
    {
        IServiceProvider services = context.HttpContext.RequestServices;
        ILogger logger = services.GetRequiredService<ILoggerFactory>().CreateLogger<GoogleOpenIdConnectSetup>();
        LogRemoteFailure(logger, context.Failure?.GetType().Name ?? "unknown", context.Failure?.Message ?? "");

        await services.GetRequiredService<AccountAudit>().WriteAsync(
            IdentityAuditActions.ExternalLogin, AuditOutcome.Failure, actor: null, target: null,
            context.HttpContext.Connection.RemoteIpAddress, context.HttpContext.RequestAborted);

        string? returnUrl = context.Properties?.Items.TryGetValue(ExternalAuth.ReturnUrlItem, out string? value) == true ? value : null;
        if (services.GetRequiredService<ReturnUrlAllowList>().Match(returnUrl) is { } allowed)
        {
            context.Response.Redirect(ReturnUrlAllowList.WithParameter(allowed, ExternalAuth.Outcomes.ErrorParameter, ExternalAuth.Outcomes.Failed));
        }
        else
        {
            // Empty 400: UseStatusCodePages writes the ProblemDetails body.
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
        }

        context.HandleResponse();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Google sign-in failed at the callback ({FailureType}): {FailureMessage}")]
    private static partial void LogRemoteFailure(ILogger logger, string failureType, string failureMessage);
}
