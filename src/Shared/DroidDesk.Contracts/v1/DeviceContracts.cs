using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Role of a device in the DroidDesk ecosystem.
/// </summary>
public enum DeviceRole
{
    WindowsAgent = 1,
    AndroidClient = 2,
    HomeGateway = 3
}

/// <summary>
/// Lifecycle state of a registered device.
/// </summary>
public enum DeviceStatus
{
    PendingPairing = 1,
    Paired = 2,
    Revoked = 3
}

/// <summary>
/// Request to register a new device public identity with the control plane.
/// </summary>
public sealed record RegisterDeviceRequest
{
    [Required]
    [StringLength(128, MinimumLength = 3)]
    public required string DeviceName { get; init; }

    [Required]
    public required DeviceRole Role { get; init; }

    /// <summary>Base64-encoded X.509/Ed25519/ECDSA public key (never a private key).</summary>
    [Required]
    [StringLength(4096, MinimumLength = 32)]
    public required string PublicKeyBase64 { get; init; }

    /// <summary>Hardware/OS platform descriptor (e.g., Windows 11, Android 15).</summary>
    [StringLength(128)]
    public string? PlatformInfo { get; init; }
}

/// <summary>
/// Response returned after device registration.
/// </summary>
public sealed record RegisterDeviceResponse
{
    public required Guid DeviceId { get; init; }
    public required DeviceStatus Status { get; init; }
    public required DateTimeOffset RegisteredAtUtc { get; init; }
}

/// <summary>
/// Summary of a registered device for listing endpoints.
/// </summary>
public sealed record DeviceSummaryDto
{
    public required Guid DeviceId { get; init; }
    public required string DeviceName { get; init; }
    public required DeviceRole Role { get; init; }
    public required DeviceStatus Status { get; init; }
    public required string PublicKeyThumbprint { get; init; }
    public DateTimeOffset? LastSeenAtUtc { get; init; }
}

/// <summary>
/// Request to initiate or complete mutual pairing between two devices.
/// </summary>
public sealed record PairDeviceRequest
{
    [Required]
    public required Guid TargetDeviceId { get; init; }

    /// <summary>Cryptographic challenge signed by the initiating device's private key.</summary>
    [Required]
    public required string SignedChallengeBase64 { get; init; }

    /// <summary>One-time pairing code displayed out-of-band on the target device.</summary>
    [Required]
    [StringLength(16, MinimumLength = 6)]
    public required string PairingCode { get; init; }
}

/// <summary>
/// Response for a pairing operation.
/// </summary>
public sealed record PairDeviceResponse
{
    public required Guid PairingId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required bool Paired { get; init; }
    public required DateTimeOffset PairedAtUtc { get; init; }
}

/// <summary>
/// Request to revoke a device's trust and active sessions.
/// </summary>
public sealed record RevokeDeviceRequest
{
    [Required]
    [StringLength(256, MinimumLength = 3)]
    public required string Reason { get; init; }
}

/// <summary>
/// Health status report for a registered device.
/// </summary>
public sealed record DeviceHealthDto
{
    public required Guid DeviceId { get; init; }
    public required bool IsOnline { get; init; }
    public required DateTimeOffset ReportedAtUtc { get; init; }
    public string? AgentVersion { get; init; }
}
