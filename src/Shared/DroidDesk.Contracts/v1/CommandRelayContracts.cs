using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Metadata describing a predefined, allowlisted command profile exposed to Android.
/// </summary>
public sealed record CommandProfileDto
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public bool RequiresConfirmation { get; init; }
    public int TimeoutSeconds { get; init; } = 15;
}

/// <summary>
/// API request body for executing an allowlisted command profile on a paired Windows PC.
/// Accepts command key/profile only; arbitrary shell strings are rejected.
/// </summary>
public sealed record ExecuteCommandApiRequest
{
    public Guid? SessionId { get; init; }

    [Required]
    [StringLength(128, MinimumLength = 2)]
    public required string CommandKey { get; init; }

    public IReadOnlyDictionary<string, string>? Parameters { get; init; }
}

/// <summary>
/// Authenticated, correlated command-execution relay request sent to a paired Windows Agent.
/// </summary>
public sealed record CommandRelayRequestDto
{
    public required string CorrelationId { get; init; }
    public required Guid CommandId { get; init; }
    public required Guid CallerDeviceId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required Guid SessionId { get; init; }
    public required string CommandKey { get; init; }
    public IReadOnlyDictionary<string, string>? Parameters { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public bool IsCancel { get; init; }
}

/// <summary>
/// Correlated command-execution response returned by a paired Windows Agent.
/// </summary>
public sealed record CommandRelayResponseDto
{
    public required string CorrelationId { get; init; }
    public required Guid ResponderDeviceId { get; init; }
    public required bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public CommandStatusDto? Result { get; init; }
}
