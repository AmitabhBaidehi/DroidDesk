using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Status of a Wake-on-LAN request.
/// </summary>
public enum WakeStatus
{
    Queued = 1,
    PacketSent = 2,
    DeviceOnline = 3,
    TimedOut = 4,
    Failed = 5
}

/// <summary>
/// Request to wake a registered Windows device via an always-on home gateway.
/// </summary>
public sealed record WakeDeviceRequest
{
    [Required]
    public required Guid TargetDeviceId { get; init; }

    [Required]
    public required Guid GatewayDeviceId { get; init; }
}

/// <summary>
/// Status response for a Wake-on-LAN request.
/// </summary>
public sealed record WakeStatusResponse
{
    public required Guid WakeRequestId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public required WakeStatus Status { get; init; }
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}
