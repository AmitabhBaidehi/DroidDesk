using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// State of a remote management session.
/// </summary>
public enum SessionState
{
    Requested = 1,
    Negotiating = 2,
    Active = 3,
    Terminated = 4
}

/// <summary>
/// Request to create a new remote session between an Android client and a Windows agent.
/// </summary>
public sealed record CreateSessionRequest
{
    [Required]
    public required Guid TargetWindowsDeviceId { get; init; }

    /// <summary>Requested capabilities (e.g., "monitoring", "files", "desktop").</summary>
    [Required]
    [MinLength(1)]
    public required IReadOnlyList<string> RequestedCapabilities { get; init; }
}

/// <summary>
/// Response containing created session details.
/// </summary>
public sealed record CreateSessionResponse
{
    public required Guid SessionId { get; init; }
    public required SessionState State { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}

/// <summary>
/// Current status of a remote session.
/// </summary>
public sealed record SessionStatusDto
{
    public required Guid SessionId { get; init; }
    public required Guid ClientDeviceId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required SessionState State { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? TerminatedAtUtc { get; init; }
}

/// <summary>
/// Control-plane signaling message (e.g., SDP offer/answer or ICE candidate).
/// </summary>
public sealed record SignalingMessageDto
{
    [Required]
    public required Guid SessionId { get; init; }

    [Required]
    public required Guid SenderDeviceId { get; init; }

    [Required]
    [StringLength(64)]
    public required string MessageType { get; init; }

    [Required]
    public required string Payload { get; init; }
}
