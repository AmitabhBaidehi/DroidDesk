using DroidDesk.Contracts.v1;

namespace DroidDesk.Server.Contracts;

/// <summary>
/// Manages device public identities and trust lifecycle (never stores private keys).
/// </summary>
public interface IDeviceIdentityService
{
    Task<RegisterDeviceResponse> RegisterAsync(RegisterDeviceRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeviceSummaryDto>> ListDevicesAsync(CancellationToken cancellationToken = default);
    Task<DeviceSummaryDto?> GetDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default);
    Task<bool> RevokeDeviceAsync(Guid deviceId, RevokeDeviceRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages mutual cryptographic pairing challenges between devices.
/// </summary>
public interface IDevicePairingService
{
    Task<string> IssueChallengeAsync(Guid targetDeviceId, CancellationToken cancellationToken = default);
    Task<PairDeviceResponse> CompletePairingAsync(Guid initiatingDeviceId, PairDeviceRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Verifies mutual device authentication independent of network transport (e.g., WireGuard).
/// </summary>
public interface IDeviceAuthenticationService
{
    Task<bool> VerifySignatureAsync(Guid deviceId, ReadOnlyMemory<byte> payload, ReadOnlyMemory<byte> signature, CancellationToken cancellationToken = default);
}

/// <summary>
/// Enforces capability-based authorization for authenticated devices and sessions.
/// </summary>
public interface IAuthorizationPolicyService
{
    Task<bool> IsAuthorizedAsync(Guid deviceId, Guid sessionId, string requiredCapability, CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages secure remote session establishment and termination.
/// </summary>
public interface ISessionManager
{
    Task<CreateSessionResponse> CreateSessionAsync(Guid clientDeviceId, CreateSessionRequest request, CancellationToken cancellationToken = default);
    Task<SessionStatusDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
    Task<bool> TerminateSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Authorizes whether a device is a participant of an active, unexpired remote session.
/// </summary>
public interface ISessionAuthorizationService
{
    Task<bool> IsDeviceAuthorizedForSessionAsync(Guid deviceId, Guid sessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Records tamper-evident security audit events.
/// </summary>
public interface IAuditLogger
{
    Task LogEventAsync(string eventType, Guid? actorDeviceId, string correlationId, string summary, CancellationToken cancellationToken = default);
}
