using FluentValidation;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Persistence;
using TicketRush.Modules.Identity.Accounts;
using TicketRush.Modules.Identity.Contracts;
using TicketRush.Modules.Identity.Data;
using TicketRush.Modules.Identity.External;
using TicketRush.Modules.Identity.Features.Antiforgery;
using TicketRush.Modules.Identity.Features.ChangePassword;
using TicketRush.Modules.Identity.Features.ConfirmEmail;
using TicketRush.Modules.Identity.Features.ExternalExchange;
using TicketRush.Modules.Identity.Features.ForgotPassword;
using TicketRush.Modules.Identity.Features.GoogleSignIn;
using TicketRush.Modules.Identity.Features.LinkGoogle;
using TicketRush.Modules.Identity.Features.Login;
using TicketRush.Modules.Identity.Features.Logout;
using TicketRush.Modules.Identity.Features.Refresh;
using TicketRush.Modules.Identity.Features.Register;
using TicketRush.Modules.Identity.Features.RequestOtp;
using TicketRush.Modules.Identity.Features.ResendConfirmation;
using TicketRush.Modules.Identity.Features.ResetPassword;
using TicketRush.Modules.Identity.Features.SetPassword;
using TicketRush.Modules.Identity.Features.UnlinkGoogle;
using TicketRush.Modules.Identity.Features.VerifyOtp;
using TicketRush.Modules.Identity.Otp;
using TicketRush.Modules.Identity.Seeding;
using TicketRush.Modules.Identity.Tokens;

namespace TicketRush.Modules.Identity;

public static class IdentityModule
{
    /// <summary>Request body cap for every Identity endpoint (see MapIdentityModule).</summary>
    public const long MaxRequestBodySizeBytes = 16 * 1024;

    /// <summary>
    /// Everything the Api needs: Identity (users, roles, lockout, tokens), the account slices, the links in account
    /// emails, JWT issuing and the JWT bearer authentication scheme, Google sign-in (the "google" OpenID Connect
    /// scheme and its "External" cookie), and the Organizer/Admin policies. Needs
    /// <c>AddAuditLog()</c> and <c>AddEmail()</c> from the host, which also picks the default authentication scheme.
    /// </summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Every IValidator<T> in this module, including internal ones (slices keep their validators internal).
        services.AddValidatorsFromAssembly(typeof(IdentityModule).Assembly, includeInternalTypes: true);

        services.AddIdentityDatabase();
        services.AddIdentityAccounts();

        services.AddOptions<AccountLinkOptions>()
            .BindConfiguration(AccountLinkOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                links => AccountLinkOptions.IsValidBaseUrl(links.AppBaseUrl),
                $"{AccountLinkOptions.SectionName}:{nameof(AccountLinkOptions.AppBaseUrl)} must be an absolute http(s) URL with no query or fragment.")
            .ValidateOnStart();
        services.AddSingleton<AccountEmails>();

        services.AddJwtTokens();
        services.AddOtp();
        services.AddExternalAuthentication();
        services.AddScoped<ExternalLoginCodes>();

        services.AddAuthorizationBuilder()
            .AddPolicy(AppPolicies.Organizer, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(AppRoles.Organizer, AppRoles.Admin))
            .AddPolicy(AppPolicies.Admin, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(AppRoles.Admin));

        // One handler per slice, scoped like the DbContext and UserManager they use.
        services.AddScoped<RegisterHandler>();
        services.AddScoped<ConfirmEmailHandler>();
        services.AddScoped<ResendConfirmationHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<ForgotPasswordHandler>();
        services.AddScoped<ResetPasswordHandler>();
        services.AddScoped<RefreshHandler>();
        services.AddScoped<LogoutHandler>();
        services.AddScoped<ChangePasswordHandler>();
        services.AddScoped<RequestOtpHandler>();
        services.AddScoped<VerifyOtpHandler>();
        services.AddScoped<GoogleCallbackHandler>();
        services.AddScoped<ExternalExchangeHandler>();
        services.AddScoped<UnlinkGoogleHandler>();
        services.AddScoped<SetPasswordHandler>();

        return services;
    }

    /// <summary>
    /// Just the module's DbContext (schema "identity"). Called by <see cref="AddIdentityModule"/>, and on its own by
    /// TicketRush.MigrationService, which migrates the schema but serves no endpoints.
    /// </summary>
    public static IServiceCollection AddIdentityDatabase(this IServiceCollection services) =>
        services.AddModuleDbContext<IdentityDbContext>(IdentityDbContext.Schema);

    /// <summary>
    /// For TicketRush.MigrationService, after <see cref="AddIdentityDatabase"/>: bootstraps the first admin from
    /// "Identity:BootstrapAdmin" once the migrations (which seed the roles) have run. Needs <c>AddAuditLog()</c>.
    /// </summary>
    public static IServiceCollection AddIdentitySeeding(this IServiceCollection services)
    {
        services.AddIdentityAccounts();
        services.AddOptions<BootstrapAdminOptions>().BindConfiguration(BootstrapAdminOptions.SectionName);
        services.AddSingleton<IModuleSeeder, BootstrapAdminSeeder>();
        return services;
    }

    /// <summary>
    /// ASP.NET Core Identity's core services only (ADR-0007): AddIdentityCore, not AddIdentity, which would also add
    /// cookie authentication; the API authenticates with bearer JWTs (Step 8). Shared by the Api and the migrator, so
    /// the bootstrap admin gets the same password rules as everyone else.
    /// </summary>
    private static IServiceCollection AddIdentityAccounts(this IServiceCollection services)
    {
        if (services.Any(service => service.ServiceType == typeof(AppUserManager)))
        {
            return services;
        }

        services.TryAddSingleton(TimeProvider.System);

        // Encrypts and signs the email tokens. Keys: the default per-machine key ring for now. Phase 4 (several
        // instances) needs one shared, persisted key ring, or a token issued by one instance fails on another.
        services.AddDataProtection().SetApplicationName("TicketRush");

        services.AddOptions<TokenLifetimeOptions>()
            .BindConfiguration(TokenLifetimeOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddIdentityCore<AppUser>(options =>
            {
                // Sign-in needs a confirmed email; every email belongs to at most one account.
                options.SignIn.RequireConfirmedEmail = true;
                options.User.RequireUniqueEmail = true;

                // The user name is the email, already validated by the slices; Identity's default whitelist
                // (letters, digits, -._@+) would reject valid addresses such as o'brien@example.com.
                options.User.AllowedUserNameCharacters = string.Empty;

                // 5 wrong passwords in a row lock the account for 15 minutes.
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                // NIST SP 800-63B: long passwords, no forced character classes (they push people to "Password1!").
                // The maximum length (AccountRules.MaxPasswordLength) is checked by the request validators.
                options.Password.RequiredLength = AccountRules.MinPasswordLength;
                options.Password.RequiredUniqueChars = AccountRules.MinUniquePasswordChars;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // The two account-email flows use the clock-aware providers (TimeLimitedTokenProvider).
                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider.Name;
                options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.Name;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<IdentityDbContext>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.Name)
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.Name)
            .AddUserManager<AppUserManager>();

        services.AddScoped<PasswordTimingEqualizer>();
        services.AddScoped<AccountAudit>();
        return services;
    }

    /// <summary>
    /// Access tokens (ES256 JWTs) and refresh tokens, and the "Bearer" authentication scheme that checks them.
    /// The signing key comes from configuration ("Identity:Jwt:SigningKey", a secret) and is checked at startup.
    /// </summary>
    private static IServiceCollection AddJwtTokens(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();

        services.AddSingleton<JwtSigningKeys>();
        services.AddSingleton<AccessTokenIssuer>();
        services.AddScoped<SessionTokens>();
        services.AddSingleton<TokenCookies>();

        // The handler itself; its options (keys, algorithms, issuer, audience, clock) come from JwtBearerSetup.
        services.AddAuthentication().AddJwtBearer();
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, JwtBearerSetup>();

        return services;
    }

    /// <summary>
    /// One-time sign-in codes: the HMAC pepper (a secret, checked at startup), the hasher and the per-email limiter.
    /// </summary>
    private static IServiceCollection AddOtp(this IServiceCollection services)
    {
        services.AddOptions<OtpOptions>()
            .BindConfiguration(OtpOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<OtpOptions>, OtpOptionsValidator>();

        // OtpOptionsValidator already ran (ValidateOnStart), so the pepper decodes.
        services.AddSingleton(provider =>
            new OtpCodeHasher(OtpOptions.DecodePepper(provider.GetRequiredService<IOptions<OtpOptions>>().Value.Pepper)!));
        services.AddSingleton<OtpEmailRateLimiter>();

        return services;
    }

    public static IEndpointRouteBuilder MapIdentityModule(this IEndpointRouteBuilder endpoints)
    {
        // /api/v1/identity/...
        // Every Identity endpoint is a credential flow (register, login, refresh, OTP, password reset), so the whole
        // group gets the strict per-IP auth limiter and a small body cap: none of these requests is more than a few
        // hundred bytes of JSON, so 16 KB leaves plenty of room and the global 1 MB limit would only help an attacker.
        RouteGroupBuilder group = endpoints.MapModuleGroup("identity", "Identity")
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithMaxRequestBodySize(MaxRequestBodySizeBytes);

        group.MapRegister();
        group.MapConfirmEmail();
        group.MapResendConfirmation();
        group.MapLogin();
        group.MapForgotPassword();
        group.MapResetPassword();
        group.MapRefresh();
        group.MapLogout();
        group.MapChangePassword();
        group.MapAntiforgery();
        group.MapRequestOtp();
        group.MapVerifyOtp();
        group.MapGoogleSignIn();
        group.MapExternalExchange();
        group.MapLinkGoogle();
        group.MapUnlinkGoogle();
        group.MapSetPassword();

        return endpoints;
    }
}
