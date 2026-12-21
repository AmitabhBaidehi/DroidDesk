using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Execution state of an authorized command.
/// </summary>
public enum CommandExecutionState
{
    Queued = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
    Rejected = 6
}

/// <summary>
/// Request to execute an allowlisted, policy-checked command on the target Windows agent.
/// Arbitrary raw shell strings are intentionally not supported.
/// </summary>
public sealed record ExecuteCommandRequest
{
    [Required]
    public required Guid SessionId { get; init; }

    /// <summary>Identifier of an allowlisted command template (e.g., "service.status").</summary>
    [Required]
    [StringLength(128, MinimumLength = 2)]
    public required string CommandKey { get; init; }

    /// <summary>Structured, validated parameters for the allowlisted command.</summary>
    public IReadOnlyDictionary<string, string>? Parameters { get; init; }
}

/// <summary>
/// Status and output summary of an authorized command.
/// </summary>
public sealed record CommandStatusDto
{
    public required Guid CommandId { get; init; }
    public required Guid SessionId { get; init; }
    public required string CommandKey { get; init; }
    public required CommandExecutionState State { get; init; }
    public int? ExitCode { get; init; }
    public string? StandardOutput { get; init; }
    public string? StandardError { get; init; }
    public required DateTimeOffset RequestedAtUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
}

/// <summary>
/// Request to cancel a running command.
/// </summary>
public sealed record CancelCommandRequest
{
    [StringLength(256)]
    public string? Reason { get; init; }
}
