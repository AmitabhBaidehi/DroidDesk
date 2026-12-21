using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Bootstrap payload encoded in the Windows Agent QR code for Android pairing.
/// </summary>
public sealed record QrPairingBootstrapDto
{
    [Required]
    public required Guid TargetDeviceId { get; init; }

    [Required]
    public required string TargetDeviceName { get; init; }

    [Required]
    public required string ChallengeToken { get; init; }

    [Required]
    public required DateTimeOffset ExpiresAtUtc { get; init; }

    [Required]
    public required string ServerBaseUrl { get; init; }
}

/// <summary>
/// Request from Windows Agent to create a short-lived single-use pairing challenge.
/// </summary>
public sealed record CreatePairingChallengeRequest
{
    [Range(30, 600)]
    public int TtlSeconds { get; init; } = 180;
}

/// <summary>
/// Response containing a newly issued single-use pairing challenge.
/// </summary>
public sealed record CreatePairingChallengeResponse
{
    public required Guid PairingSessionId { get; init; }
    public required string ChallengeToken { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public string? ShortCode { get; init; }
}

/// <summary>
/// Request from Android to pair with a Windows Agent using the scanned QR challenge.
/// </summary>
public sealed record InitiatePairingRequest
{
    [Required]
    public required Guid TargetDeviceId { get; init; }

    [Required]
    [StringLength(128, MinimumLength = 16)]
    public required string ChallengeToken { get; init; }

    /// <summary>Signature of ChallengeToken using Android's ECDSA P-256 private key.</summary>
    [Required]
    public required string InitiatorSignatureBase64 { get; init; }
}

/// <summary>
/// Response returned when Android initiates pairing (awaiting explicit Windows user approval).
/// </summary>
public sealed record InitiatePairingResponse
{
    public required Guid PairingSessionId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required string Status { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public string? ShortCode { get; init; }
}

/// <summary>
/// Request from Windows Agent to approve or reject a pending pairing session after user confirmation.
/// </summary>
public sealed record ApprovePairingRequest
{
    [Required]
    public required Guid PairingSessionId { get; init; }

    [Required]
    public required bool Approved { get; init; }

    /// <summary>Signature of PairingSessionId + ChallengeToken using Windows' ECDSA P-256 private key.</summary>
    [Required]
    public required string TargetSignatureBase64 { get; init; }
}

/// <summary>
/// Result of pairing approval.
/// </summary>
public sealed record ApprovePairingResponse
{
    public required Guid PairingSessionId { get; init; }
    public required bool Paired { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
}

/// <summary>
/// Periodic heartbeat and system telemetry submitted by an authenticated Windows Agent.
/// </summary>
public sealed record DeviceHeartbeatRequest
{
    [Required]
    [StringLength(128)]
    public required string Hostname { get; init; }

    [Required]
    [StringLength(128)]
    public required string WindowsVersion { get; init; }

    [Required]
    [StringLength(64)]
    public required string AgentVersion { get; init; }

    [Required]
    public required SystemSummaryDto SystemSummary { get; init; }
}

/// <summary>
/// Response acknowledging a device heartbeat.
/// </summary>
public sealed record DeviceHeartbeatResponse
{
    public required Guid DeviceId { get; init; }
    public required DateTimeOffset ReceivedAtUtc { get; init; }
}

/// <summary>
/// Detailed device status and latest telemetry returned by GET /api/v1/devices/{deviceId}/status.
/// </summary>
public sealed record DeviceStatusDetailDto
{
    public required Guid DeviceId { get; init; }
    public required string DeviceName { get; init; }
    public required DeviceRole Role { get; init; }
    public required DeviceStatus Status { get; init; }
    public required bool IsOnline { get; init; }
    public string? Hostname { get; init; }
    public string? WindowsVersion { get; init; }
    public string? AgentVersion { get; init; }
    public DateTimeOffset? LastHeartbeatUtc { get; init; }
    public SystemSummaryDto? LatestSystemSummary { get; init; }
}
