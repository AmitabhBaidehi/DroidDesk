namespace DroidDesk.Contracts.v1;

/// <summary>
/// Supported remote file-operation relay commands routed from the Control Plane to a paired Windows Agent.
/// </summary>
public enum FileRelayOperationType
{
    ListRoots = 1,
    ListDirectory = 2,
    GetMetadata = 3,
    CreateDirectory = 4,
    Rename = 5,
    Delete = 6,
    UploadBegin = 7,
    UploadChunk = 8,
    UploadCommit = 9,
    DownloadBegin = 10,
    CancelTransfer = 11
}

/// <summary>
/// Authenticated, correlated file-operation request sent to a specific paired Windows Agent.
/// </summary>
public sealed record FileRelayRequestDto
{
    public required string CorrelationId { get; init; }
    public required FileRelayOperationType OperationType { get; init; }
    public required Guid CallerDeviceId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required Guid SessionId { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public string PayloadJson { get; init; } = "{}";
}

/// <summary>
/// Correlated response returned by a paired Windows Agent for a file-operation request.
/// </summary>
public sealed record FileRelayResponseDto
{
    public required string CorrelationId { get; init; }
    public required Guid ResponderDeviceId { get; init; }
    public required bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public string? PayloadJson { get; init; }
}

/// <summary>
/// Bounded chunk payload for streaming upload or download over the authenticated relay.
/// Raw decoded chunk size must not exceed 64 KiB by default.
/// </summary>
public sealed record FileRelayChunkDto
{
    public required Guid TransferId { get; init; }
    public required string CorrelationId { get; init; }
    public required Guid CallerDeviceId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required Guid SessionId { get; init; }
    public required int ChunkIndex { get; init; }
    public required string DataBase64 { get; init; }
    public required bool IsLastChunk { get; init; }
}

/// <summary>
/// Payload for <see cref="FileRelayOperationType.UploadBegin"/>.
/// </summary>
public sealed record FileRelayUploadBeginDto
{
    public required Guid TransferId { get; init; }
    public required FileLocationRequest Target { get; init; }
    public bool Overwrite { get; init; }
    public long ExpectedSizeBytes { get; init; }
    public string? ExpectedSha256Hex { get; init; }
}

/// <summary>
/// Payload for <see cref="FileRelayOperationType.UploadCommit"/>.
/// </summary>
public sealed record FileRelayUploadCommitDto
{
    public required Guid TransferId { get; init; }
    public string? ExpectedSha256Hex { get; init; }
}

/// <summary>
/// Payload for <see cref="FileRelayOperationType.DownloadBegin"/>.
/// </summary>
public sealed record FileRelayDownloadBeginDto
{
    public required Guid TransferId { get; init; }
    public required FileLocationRequest Target { get; init; }
    public int ChunkSizeBytes { get; init; } = 64 * 1024;
}

/// <summary>
/// Payload for <see cref="FileRelayOperationType.CancelTransfer"/>.
/// </summary>
public sealed record FileRelayCancelDto
{
    public required Guid TransferId { get; init; }
}
