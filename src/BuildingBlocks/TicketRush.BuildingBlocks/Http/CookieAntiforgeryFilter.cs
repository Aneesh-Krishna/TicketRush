using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace TicketRush.BuildingBlocks.Http;

/// <summary>
/// CSRF protection for cookie-authenticated requests. A state-changing request (anything but GET, HEAD, OPTIONS,
/// TRACE) whose access token came from a cookie must carry a valid antiforgery token
/// (<see cref="IAntiforgery.ValidateRequestAsync"/>: the request token in the header, matching the antiforgery
/// cookie and the signed-in user), or it gets 400. Bearer and anonymous requests pass through: the browser never
/// attaches an Authorization header by itself, so they can't be forged cross-site.
/// <para>
/// <see cref="ModuleEndpointExtensions.MapModuleGroup"/> adds this filter to every module's route group, so a new
/// endpoint is protected without anyone remembering to opt in. Endpoints carry <see cref="CookieAntiforgeryMetadata"/>
/// so a test can prove it.
/// </para>
/// </summary>
public sealed class CookieAntiforgeryFilter : IEndpointFilter
{
    public const string ErrorCode = "antiforgery.invalid_token";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        HttpContext httpContext = context.HttpContext;
        if (IsSafeMethod(httpContext.Request.Method) || !CookieAuthentication.IsAuthenticatedByCookie(httpContext))
        {
            return await next(context);
        }

        // The antiforgery cookie is Secure-only, and IAntiforgery throws (a 500) when asked to check it over plain
        // HTTP. A browser never sends Secure cookies over HTTP, so this is a misconfigured or hand-made client: 400.
        if (!httpContext.Request.IsHttps)
        {
            return Invalid();
        }

        IAntiforgery antiforgery = httpContext.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(httpContext);
        }
        catch (AntiforgeryValidationException)
        {
            // Missing, wrong, or issued for another user. The exception's message says which; the client gets none of it.
            return Invalid();
        }

        return await next(context);
    }

    private static ProblemHttpResult Invalid() => TypedResults.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Invalid antiforgery token.",
        detail: "Cookie-authenticated requests that change state must be sent over HTTPS with a valid antiforgery token.",
        extensions: new Dictionary<string, object?> { ["code"] = ErrorCode });

    // RFC 9110 safe methods: they must not change state, so a forged one can't do harm.
    private static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);
}

/// <summary>Endpoint metadata: this endpoint runs <see cref="CookieAntiforgeryFilter"/>.</summary>
public sealed class CookieAntiforgeryMetadata
{
    public static readonly CookieAntiforgeryMetadata Instance = new();

    private CookieAntiforgeryMetadata()
    {
    }
}
