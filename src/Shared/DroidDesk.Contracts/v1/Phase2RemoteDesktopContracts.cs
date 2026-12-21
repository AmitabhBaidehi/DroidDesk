using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Supported remote input event types.
/// </summary>
public enum RemoteInputType
{
    MouseMove = 1,
    LeftClick = 2,
    RightClick = 3,
    DoubleClick = 4,
    Scroll = 5,
    KeyText = 6,
    KeyCode = 7,
    LeftDown = 8,
    LeftUp = 9,
    KeyDown = 10,
    KeyUp = 11
}

/// <summary>
/// Authenticated remote input event sent during an active, authorized session.
/// Coordinates are normalized [0.0, 1.0] or validated against active display bounds.
/// </summary>
public sealed record RemoteInputEventDto
{
    [Required]
    public required Guid SessionId { get; init; }

    [Required]
    public required RemoteInputType InputType { get; init; }

    /// <summary>Display X coordinate in pixels (validated against active display bounds).</summary>
    [Range(0, 16384)]
    public int X { get; init; }

    /// <summary>Display Y coordinate in pixels (validated against active display bounds).</summary>
    [Range(0, 16384)]
    public int Y { get; init; }

    /// <summary>Vertical scroll delta.</summary>
    [Range(-1200, 1200)]
    public int ScrollDelta { get; init; }

    /// <summary>Optional text for KeyText input.</summary>
    [StringLength(256)]
    public string? Text { get; init; }

    /// <summary>Optional virtual key code for KeyCode input.</summary>
    [Range(0, 255)]
    public int VirtualKeyCode { get; init; }
}

/// <summary>
/// H.264 video encoder configuration (initial target: 720p adaptive FPS, CPU-compatible).
/// </summary>
public sealed record VideoEncoderConfigDto
{
    [Range(320, 3840)]
    public int Width { get; init; } = 1280;

    [Range(240, 2160)]
    public int Height { get; init; } = 720;

    [Range(5, 60)]
    public int TargetFps { get; init; } = 30;

    [Range(250_000, 20_000_000)]
    public int TargetBitrateBps { get; init; } = 2_500_000;

    /// <summary>Hardware encoding is optional; CPU fallback is always supported.</summary>
    public bool PreferHardwareEncoder { get; init; } = false;
}

/// <summary>
/// ICE/STUN/TURN server configuration returned to authenticated session participants.
/// </summary>
public sealed record IceServerConfigDto
{
    public required string Urls { get; init; }
    public string? Username { get; init; }
    public string? Credential { get; init; }
}
