using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace TicketRush.IntegrationTests.Infrastructure;

/// <summary>
/// Test-only additions around the Api's real pipeline. Nothing here exists in the Api itself.
/// <list type="bullet">
/// <item>Before the pipeline: TestServer has no sockets, so it sets <c>Connection.LocalPort</c> the way Kestrel would:
/// the public port, or the port named in <see cref="LocalPortHeader"/>.</item>
/// <item>After the pipeline: <see cref="ThrowPath"/> throws. Middleware added after <c>next(app)</c> runs only for
/// requests no endpoint matched, and still inside the Api's correlation, logging and exception middleware,
/// so it behaves like a throwing endpoint.</item>
/// </list>
/// </summary>
internal sealed class TestPipelineStartupFilter : IStartupFilter
{
    public const string LocalPortHeader = "X-Test-Local-Port";
    public const string ThrowPath = "/__test/throw";

    /// <summary>The exception message. Tests check it is logged but never sent to the client.</summary>
    public const string ExceptionMessage = "Npgsql: password authentication failed for user 'ticketrush_admin' at 10.0.3.7";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.LocalPort =
                int.TryParse(context.Request.Headers[LocalPortHeader], out int port) ? port : TicketRushApiFactory.PublicPort;
            return nextMiddleware(context);
        });

        next(app);

        app.Use((context, nextMiddleware) =>
            context.Request.Path == ThrowPath
                ? throw new InvalidOperationException(ExceptionMessage)
                : nextMiddleware(context));
    };
}
