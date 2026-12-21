using DroidDesk.Contracts.v1;
using DroidDesk.Protocol;
using Xunit;

namespace DroidDesk.Server.Tests;

public sealed class ContractTests
{
    [Fact]
    public void ApiVersions_V1_IsConsistent()
    {
        Assert.Equal("1.0", ApiVersions.V1);
        Assert.Equal("api/v1", ApiVersions.RoutePrefix);
    }

    [Fact]
    public void ProtocolEnvelope_PreservesMetadataAndPayload()
    {
        var metadata = new RequestMetadata
        {
            RequestId = "req-1",
            CorrelationId = "corr-1"
        };

        var envelope = new ProtocolEnvelope<string>
        {
            Metadata = metadata,
            MessageType = "test.ping",
            Payload = "pong"
        };

        Assert.Equal("req-1", envelope.Metadata.RequestId);
        Assert.Equal("corr-1", envelope.Metadata.CorrelationId);
        Assert.Equal("pong", envelope.Payload);
    }
}
