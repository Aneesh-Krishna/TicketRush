using System.Net;
using System.Text.Json;

using Serilog.Events;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class ExceptionHandlingTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Fact]
    public async Task Unhandled_exception_returns_generic_500_problem_details()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(TestPipelineStartupFilter.ThrowPath, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        JsonElement problem = body.RootElement;
        problem.GetProperty("status").GetInt32().ShouldBe(500);
        problem.GetProperty("title").GetString().ShouldBe("An unexpected error occurred.");
        problem.GetProperty("traceId").GetString().ShouldNotBeNull().ShouldMatch("^[0-9a-f]{32}$");
        problem.GetProperty("correlationId").GetString()
            .ShouldBe(response.Headers.GetValues("X-Correlation-Id").Single());
    }

    [Fact]
    public async Task Unhandled_exception_response_contains_no_exception_details()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(TestPipelineStartupFilter.ThrowPath, UriKind.Relative), CancellationToken);
        string body = await response.Content.ReadAsStringAsync(CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        body.ShouldNotContain("password authentication failed");
        body.ShouldNotContain("10.0.3.7");
        body.ShouldNotContain(nameof(InvalidOperationException));
        body.ShouldNotContain("TestPipelineStartupFilter"); // a stack frame
        body.ShouldNotContain(" at ");
    }

    [Fact]
    public async Task Unhandled_exception_is_logged_server_side_with_full_exception()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(TestPipelineStartupFilter.ThrowPath, UriKind.Relative), CancellationToken);

        LogEvent logged = await Factory.Logs.WaitForAsync(e => e.Exception is not null, CancellationToken);
        logged.Level.ShouldBe(LogEventLevel.Error);
        logged.Exception.ShouldBeOfType<InvalidOperationException>().Message.ShouldBe(TestPipelineStartupFilter.ExceptionMessage);
        logged.Exception.StackTrace.ShouldNotBeNullOrEmpty();
    }
}
