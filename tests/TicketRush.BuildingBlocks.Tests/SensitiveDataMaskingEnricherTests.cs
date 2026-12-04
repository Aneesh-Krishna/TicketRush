using Serilog;
using Serilog.Core;
using Serilog.Events;

using TicketRush.BuildingBlocks.Logging;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class SensitiveDataMaskingEnricherTests
{
    private const string Redacted = SensitiveDataMaskingEnricher.RedactedValue;

    [Theory]
    [InlineData("Password")]
    [InlineData("NewPassword")]
    [InlineData("password_hash")]
    [InlineData("AccessToken")]
    [InlineData("refresh_token")]
    [InlineData("Tokens")]
    [InlineData("Otp")]
    [InlineData("OtpCode")]
    [InlineData("OTPCode")]
    [InlineData("ClientSecret")]
    [InlineData("ApiKey")]
    [InlineData("api_key")]
    [InlineData("X-Api-Key")]
    [InlineData("Authorization")]
    [InlineData("Cookie")]
    [InlineData("Credentials")]
    public void Secret_properties_are_redacted(string propertyName)
    {
        LogEvent logEvent = Write($"Value {{{propertyName.Replace("-", "", StringComparison.Ordinal)}}}", "s3cr3t-value");

        Scalar(logEvent, propertyName.Replace("-", "", StringComparison.Ordinal)).ShouldBe(Redacted);
        logEvent.RenderMessage().ShouldNotContain("s3cr3t-value");
    }

    [Theory]
    [InlineData("Footprint")]   // contains "otp", but not as a word
    [InlineData("Keyword")]
    [InlineData("EventId")]
    [InlineData("CorrelationId")]
    [InlineData("IdempotencyKey")]
    public void Ordinary_properties_are_kept(string propertyName)
    {
        LogEvent logEvent = Write($"Value {{{propertyName}}}", "plain-value");

        Scalar(logEvent, propertyName).ShouldBe("plain-value");
    }

    [Fact]
    public void Email_property_is_masked()
    {
        LogEvent logEvent = Write("Login for {Email}", "alice@example.com");

        Scalar(logEvent, "Email").ShouldBe("a***@example.com");
        logEvent.RenderMessage().ShouldNotContain("alice@");
    }

    [Fact]
    public void Email_value_in_any_property_is_masked()
    {
        LogEvent logEvent = Write("Invited {Invitee}", "bob.smith@example.org");

        Scalar(logEvent, "Invitee").ShouldBe("b***@example.org");
    }

    [Fact]
    public void Email_named_property_without_at_sign_is_fully_redacted()
    {
        LogEvent logEvent = Write("Bad {UserEmail}", "not-an-email");

        Scalar(logEvent, "UserEmail").ShouldBe(Redacted);
    }

    [Fact]
    public void Destructured_object_is_masked_member_by_member()
    {
        LogEvent logEvent = Write("Register {@Request}", new { Email = "carol@example.com", Password = "hunter2", Name = "Carol" });

        StructureValue request = (StructureValue)logEvent.Properties["Request"];
        Member(request, "Email").ShouldBe("c***@example.com");
        Member(request, "Password").ShouldBe(Redacted);
        Member(request, "Name").ShouldBe("Carol");
    }

    [Fact]
    public void Nested_objects_and_lists_are_masked()
    {
        LogEvent logEvent = Write("Batch {@Batch}", new
        {
            Users = new[] { new { Email = "dan@example.com", Otp = "123456" } },
            Emails = new[] { "erin@example.com" },
        });

        StructureValue batch = (StructureValue)logEvent.Properties["Batch"];
        StructureValue user = (StructureValue)((SequenceValue)batch.Properties.Single(p => p.Name == "Users").Value).Elements[0];
        Member(user, "Email").ShouldBe("d***@example.com");
        Member(user, "Otp").ShouldBe(Redacted);
        ((ScalarValue)((SequenceValue)batch.Properties.Single(p => p.Name == "Emails").Value).Elements[0]).Value.ShouldBe("e***@example.com");
    }

    [Fact]
    public void Dictionary_entries_are_masked_by_key()
    {
        LogEvent logEvent = Write("Headers {@Headers}", new Dictionary<string, string>
        {
            ["Authorization"] = "Bearer eyJhbGciOi",
            ["Accept"] = "application/json",
        });

        DictionaryValue headers = (DictionaryValue)logEvent.Properties["Headers"];
        ((ScalarValue)headers.Elements.Single(e => (string)e.Key.Value! == "Authorization").Value).Value.ShouldBe(Redacted);
        ((ScalarValue)headers.Elements.Single(e => (string)e.Key.Value! == "Accept").Value).Value.ShouldBe("application/json");
    }

    [Fact]
    public void Non_string_secret_values_are_redacted_too()
    {
        LogEvent logEvent = Write("Pin {Pin}", 1234);

        Scalar(logEvent, "Pin").ShouldBe(Redacted);
    }

    [Theory]
    [InlineData("alice@example.com", "a***@example.com")]
    [InlineData("a@b.co", "a***@b.co")]
    [InlineData("@example.com", Redacted)]
    [InlineData("alice@", Redacted)]
    [InlineData("", Redacted)]
    public void MaskEmail_keeps_first_character_and_domain(string input, string expected)
    {
        SensitiveDataMaskingEnricher.MaskEmail(input).ShouldBe(expected);
    }

    private static LogEvent Write(string template, params object?[] values)
    {
        CollectingSink sink = new();
        using Logger logger = new LoggerConfiguration()
            .Enrich.With<SensitiveDataMaskingEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        logger.Information(template, values);

        return sink.Events.Single();
    }

    private static object? Scalar(LogEvent logEvent, string name) => ((ScalarValue)logEvent.Properties[name]).Value;

    private static object? Member(StructureValue structure, string name) =>
        ((ScalarValue)structure.Properties.Single(p => p.Name == name).Value).Value;

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
