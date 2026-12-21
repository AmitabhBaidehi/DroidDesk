using DroidDesk.Contracts.v1;

namespace DroidDesk.Protocol;

/// <summary>
/// Versioned control-plane message envelope wrapping payloads with tracing metadata.
/// </summary>
/// <typeparam name="TPayload">The contract payload type.</typeparam>
public sealed record ProtocolEnvelope<TPayload>
{
    public required RequestMetadata Metadata { get; init; }
    public required string MessageType { get; init; }
    public required TPayload Payload { get; init; }
}
