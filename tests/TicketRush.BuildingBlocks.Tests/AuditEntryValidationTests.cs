using TicketRush.BuildingBlocks.Auditing;

namespace TicketRush.BuildingBlocks.Tests;

// Writing to the database (and the append-only permissions) is covered in TicketRush.IntegrationTests.AuditLogTests.
public sealed class AuditEntryValidationTests
{
    private static readonly AuditEntry Valid = new("identity.login", AuditOutcome.Success)
    {
        ActorId = "user-1",
        Target = "session:abc",
    };

    [Fact]
    public void Validate_complete_entry_passes() => EfAuditLog.Validate(Valid);

    [Fact]
    public void Validate_entry_with_only_required_fields_passes() =>
        EfAuditLog.Validate(new AuditEntry("identity.login_failed", AuditOutcome.Failure));

    [Fact]
    public void Validate_entry_at_every_max_length_passes() =>
        EfAuditLog.Validate(Valid with
        {
            Action = new string('a', AuditEntry.MaxActionLength),
            ActorId = new string('u', AuditEntry.MaxActorIdLength),
            Target = new string('t', AuditEntry.MaxTargetLength),
        });

    [Fact]
    public void Validate_null_entry_throws() =>
        Should.Throw<ArgumentNullException>(() => EfAuditLog.Validate(null!));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_blank_action_throws(string action) =>
        Should.Throw<ArgumentException>(() => EfAuditLog.Validate(Valid with { Action = action }))
            .ParamName.ShouldBe(nameof(AuditEntry.Action));

    [Fact]
    public void Validate_null_action_throws() =>
        Should.Throw<ArgumentNullException>(() => EfAuditLog.Validate(Valid with { Action = null! }));

    [Fact]
    public void Validate_action_too_long_throws() =>
        Should.Throw<ArgumentException>(() => EfAuditLog.Validate(Valid with { Action = new string('a', AuditEntry.MaxActionLength + 1) }))
            .ParamName.ShouldBe(nameof(AuditEntry.Action));

    [Fact]
    public void Validate_actor_id_too_long_throws() =>
        Should.Throw<ArgumentException>(() => EfAuditLog.Validate(Valid with { ActorId = new string('u', AuditEntry.MaxActorIdLength + 1) }))
            .ParamName.ShouldBe(nameof(AuditEntry.ActorId));

    [Fact]
    public void Validate_target_too_long_throws() =>
        Should.Throw<ArgumentException>(() => EfAuditLog.Validate(Valid with { Target = new string('t', AuditEntry.MaxTargetLength + 1) }))
            .ParamName.ShouldBe(nameof(AuditEntry.Target));

    [Fact]
    public void Validate_undefined_outcome_throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => EfAuditLog.Validate(Valid with { Outcome = (AuditOutcome)42 }));
}
