using Serilog.Events;

using TicketRush.BuildingBlocks.Correlation;
using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed class CorrelationIdTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    private const string Header = "X-Correlation-Id";
    private static readonly Uri PingUri = new("/api/v1/catalog/ping", UriKind.Relative);

    [Theory]
    [InlineData("/api/v1/catalog/ping")]          // a normal request
    [InlineData(TestPipelineStartupFilter.ThrowPath)] // an error, which adds the exception handler's log line
    public async Task Request_logs_carry_correlation_and_trace_id(string path)
    {
        using HttpClient client = Factory.CreateClient();
        await WarmUpAsync(client); // start the host first, so its startup lines are not counted as request lines
        Factory.Logs.Clear();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), CancellationToken);
        string correlationId = response.Headers.GetValues(Header).Single();

        // The one-line request summary from UseSerilogRequestLogging is the last line of a request.
        await Factory.Logs.WaitForAsync(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal), CancellationToken);

        IReadOnlyList<LogEvent> lines = Factory.Logs.Events;
        lines.ShouldNotBeEmpty();

        // Listed by text, so a failure names the line that broke the rule.
        lines.Where(e => CorrelationIdOf(e) != correlationId).Select(Describe).ShouldBeEmpty();
        lines.Where(e => e.TraceId is null).Select(Describe).ShouldBeEmpty();
        lines.Select(e => e.TraceId).Distinct().Count().ShouldBe(1); // one request, one trace
    }

    [Fact]
    public async Task Missing_correlation_header_gets_a_generated_id()
    {
        using HttpClient client = Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(PingUri, CancellationToken);

        string echoed = response.Headers.GetValues(Header).Single();
        Guid.TryParse(echoed, out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("abc-123")]
    [InlineData("A")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")] // exactly 64
    public async Task Valid_correlation_header_is_echoed(string value)
    {
        using HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(Header, value);

        using HttpResponseMessage response = await client.GetAsync(PingUri, CancellationToken);

        response.Headers.GetValues(Header).Single().ShouldBe(value);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")] // 65 characters
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("dot.ted")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("{CorrelationId}")]
    [InlineData("")]
    public async Task Invalid_correlation_header_is_replaced_with_generated_one(string value)
    {
        using HttpClient client = Factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, PingUri);
        request.Headers.TryAddWithoutValidation(Header, value).ShouldBeTrue();

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        string echoed = response.Headers.GetValues(Header).Single();
        echoed.ShouldNotBe(value);
        Guid.TryParse(echoed, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Repeated_correlation_header_is_replaced_with_generated_one()
    {
        using HttpClient client = Factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, PingUri);
        request.Headers.Add(Header, ["first", "second"]);

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);

        Guid.TryParse(response.Headers.GetValues(Header).Single(), out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Replaced_correlation_id_is_the_one_in_the_logs()
    {
        using HttpClient client = Factory.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, PingUri);
        request.Headers.TryAddWithoutValidation(Header, "bad id");

        using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);
        string echoed = response.Headers.GetValues(Header).Single();

        LogEvent summary = await Factory.Logs.WaitForAsync(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal), CancellationToken);
        ((ScalarValue)summary.Properties[CorrelationId.LogPropertyName]).Value.ShouldBe(echoed);
    }

    private static string? CorrelationIdOf(LogEvent e) =>
        e.Properties.TryGetValue(CorrelationId.LogPropertyName, out LogEventPropertyValue? value)
            ? (value as ScalarValue)?.Value as string
            : null;

    private static string Describe(LogEvent e) =>
        $"[{e.Level}] {e.Properties.GetValueOrDefault("SourceContext")} {e.RenderMessage(System.Globalization.CultureInfo.InvariantCulture)}";

    private async Task WarmUpAsync(HttpClient client)
    {
        using HttpResponseMessage warmUp = await client.GetAsync(PingUri, CancellationToken);
        await Factory.Logs.WaitForAsync(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal), CancellationToken);
    }
}
