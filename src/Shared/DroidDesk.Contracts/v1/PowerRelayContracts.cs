using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// API request body for executing an allowlisted power operation on a paired Windows PC.
/// </summary>
public sealed record PowerExecutionRequestDto
{
    [Required]
    [StringLength(32, MinimumLength = 2)]
    public required string Action { get; init; }

    /// <summary>Countdown in seconds for scheduled shutdown/restart (5..3600).</summary>
    public int DelaySeconds { get; init; } = 30;

    /// <summary>Must be true for disruptive operations (shutdown, restart).</summary>
    public bool Confirmed { get; init; }

    /// <summary>Optional pending operation ID to verify ownership when cancelling.</summary>
    public Guid? TargetOperationId { get; init; }
}

/// <summary>
/// Structured outcome of a remote power operation executed on the target Windows Agent.
/// </summary>
public sealed record PowerOperationStatusDto
{
    public required Guid OperationId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required string Action { get; init; }
    public required string Status { get; init; }
    public int? DelaySeconds { get; init; }
    public DateTimeOffset? ScheduledForUtc { get; init; }
    public string? Message { get; init; }
    public required DateTimeOffset UpdatedAtUtc { get; init; }
    public required string CorrelationId { get; init; }
}

/// <summary>
/// Authenticated, correlated power relay request dispatched to a paired Windows Agent.
/// </summary>
public sealed record PowerRelayRequestDto
{
    public required string CorrelationId { get; init; }
    public required Guid OperationId { get; init; }
    public required Guid CallerDeviceId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required string Action { get; init; }
    public int DelaySeconds { get; init; } = 30;
    public bool Confirmed { get; init; }
    public Guid? TargetOperationId { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}

/// <summary>
/// Correlated power relay response returned by a paired Windows Agent.
/// </summary>
public sealed record PowerRelayResponseDto
{
    public required string CorrelationId { get; init; }
    public required Guid ResponderDeviceId { get; init; }
    public required bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public PowerOperationStatusDto? Result { get; init; }
}
