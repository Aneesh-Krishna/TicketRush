using TicketRush.BuildingBlocks.Http;
using TicketRush.BuildingBlocks.Results;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class ETagsTests
{
    [Fact]
    public void For_formats_a_strong_quoted_etag()
    {
        ETags.For(8312).ShouldBe("\"8312\"");
    }

    [Fact]
    public void CheckIfMatch_current_etag_passes()
    {
        ETags.CheckIfMatch("\"42\"", 42).ShouldBeNull();
    }

    [Fact]
    public void CheckIfMatch_any_listed_etag_that_is_current_passes()
    {
        ETags.CheckIfMatch("\"41\", \"42\"", 42).ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CheckIfMatch_missing_header_is_precondition_required(string? ifMatch)
    {
        ETags.CheckIfMatch(ifMatch, 42).ShouldBe(ETags.PreconditionRequired);
    }

    [Fact]
    public void CheckIfMatch_star_is_refused_as_precondition_required()
    {
        // "*" matches any version: exactly the blind overwrite If-Match is there to prevent.
        ETags.CheckIfMatch("*", 42).ShouldBe(ETags.PreconditionRequired);
    }

    [Fact]
    public void CheckIfMatch_stale_etag_is_version_mismatch()
    {
        ETags.CheckIfMatch("\"41\"", 42).ShouldBe(ETags.VersionMismatch);
    }

    [Fact]
    public void CheckIfMatch_weak_etag_never_matches()
    {
        ETags.CheckIfMatch("W/\"42\"", 42).ShouldBe(ETags.VersionMismatch);
    }

    [Theory]
    [InlineData("42")]          // unquoted
    [InlineData("\"42")]        // unterminated
    [InlineData("not an etag")]
    public void CheckIfMatch_malformed_header_is_version_mismatch(string ifMatch)
    {
        ETags.CheckIfMatch(ifMatch, 42).ShouldBe(ETags.VersionMismatch);
    }

    [Fact]
    public void CheckIfMatch_errors_map_to_412_and_428()
    {
        ResultExtensions.StatusCodeFor(ETags.VersionMismatch.Type).ShouldBe(412);
        ResultExtensions.StatusCodeFor(ETags.PreconditionRequired.Type).ShouldBe(428);
    }
}
