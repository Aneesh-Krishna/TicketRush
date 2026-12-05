using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;

using TicketRush.BuildingBlocks.Http;

namespace TicketRush.BuildingBlocks.Tests;

public sealed class RequestSizeLimitExtensionsTests
{
    [Fact]
    public void WithMaxRequestBodySize_adds_request_size_limit_metadata()
    {
        RecordingConventionBuilder builder = new();

        builder.WithMaxRequestBodySize(16 * 1024);

        builder.Metadata.OfType<IRequestSizeLimitMetadata>().Single().MaxRequestBodySize.ShouldBe(16 * 1024);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WithMaxRequestBodySize_rejects_a_size_that_is_not_positive(long maxBytes)
    {
        // 0 would reject every body, and a negative size is meaningless. "No limit" is not offered on purpose.
        RecordingConventionBuilder builder = new();

        Should.Throw<ArgumentOutOfRangeException>(() => builder.WithMaxRequestBodySize(maxBytes));
    }

    private sealed class RecordingConventionBuilder : IEndpointConventionBuilder
    {
        private readonly EndpointBuilderStub _endpoint = new();

        public IReadOnlyList<object> Metadata => [.. _endpoint.Metadata];

        public void Add(Action<EndpointBuilder> convention) => convention(_endpoint);

        private sealed class EndpointBuilderStub : EndpointBuilder
        {
            public override Microsoft.AspNetCore.Http.Endpoint Build() => throw new NotSupportedException();
        }
    }
}
