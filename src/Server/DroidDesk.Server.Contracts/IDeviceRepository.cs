using DroidDesk.Contracts.v1;

namespace DroidDesk.Server.Contracts;

/// <summary>
/// Persists device records, public credentials, pairing sessions, heartbeats, and audit events.
/// Never stores private keys.
/// </summary>
public interface IDeviceRepository
{
    Task InitializeSchemaAsync(CancellationToken cancellationToken = default);
    Task<DeviceSummaryDto?> GetDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeviceSummaryDto>> ListDevicesAsync(CancellationToken cancellationToken = default);
    Task<bool> ExistsByThumbprintAsync(string publicKeyThumbprint, CancellationToken cancellationToken = default);
    Task InsertDeviceAsync(Guid deviceId, string deviceName, DeviceRole role, DeviceStatus status, string publicKeyBase64, string publicKeyThumbprint, string? platformInfo, DateTimeOffset registeredAtUtc, CancellationToken cancellationToken = default);
    Task<string?> GetPublicKeyBase64Async(Guid deviceId, CancellationToken cancellationToken = default);
    Task<bool> UpdateDeviceStatusAsync(Guid deviceId, DeviceStatus status, CancellationToken cancellationToken = default);
}

/// <summary>
/// Processes authenticated device heartbeats and queries latest device status/telemetry.
/// </summary>
public interface IDeviceHeartbeatService
{
    Task<DeviceHeartbeatResponse> RecordHeartbeatAsync(Guid deviceId, DeviceHeartbeatRequest request, CancellationToken cancellationToken = default);
    Task<DeviceStatusDetailDto?> GetDeviceStatusAsync(Guid deviceId, CancellationToken cancellationToken = default);
}
