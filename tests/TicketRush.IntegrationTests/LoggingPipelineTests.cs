using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Serilog.Events;

using TicketRush.IntegrationTests.Infrastructure;

namespace TicketRush.IntegrationTests;

public sealed partial class LoggingPipelineTests(PostgresFixture postgres) : IntegrationTest(postgres)
{
    [Fact]
    public void Serilog_is_the_only_logging_pipeline()
    {
        // Serilog's factory ignores every other ILoggerProvider (writeToProviders: false). If this ever became
        // Microsoft's factory again, the OpenTelemetry logger provider would export each line a second time.
        ILoggerFactory factory = Factory.Services.GetRequiredService<ILoggerFactory>();

        factory.GetType().FullName.ShouldBe("Serilog.Extensions.Logging.SerilogLoggerFactory");
    }

    [Fact]
    public async Task Api_logs_mask_emails_and_never_contain_secrets()
    {
        ILogger<LoggingPipelineTests> logger = Factory.Services.GetRequiredService<ILogger<LoggingPipelineTests>>();

        LogPasswordReset(logger, "alice@example.com", "hunter2", "483920");

        LogEvent logged = await Factory.Logs.WaitForAsync(e => e.MessageTemplate.Text.StartsWith("Password reset", StringComparison.Ordinal), CancellationToken);
        string rendered = logged.RenderMessage(System.Globalization.CultureInfo.InvariantCulture);
        rendered.ShouldContain("a***@example.com");
        rendered.ShouldNotContain("alice@example.com");
        rendered.ShouldNotContain("hunter2");
        rendered.ShouldNotContain("483920");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Password reset for {Email} with {NewPassword} and {Otp}")]
    private static partial void LogPasswordReset(ILogger logger, string email, string newPassword, string otp);
}
