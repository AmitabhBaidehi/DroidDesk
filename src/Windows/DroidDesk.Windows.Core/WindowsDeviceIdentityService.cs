using System.Security.Cryptography;
using System.Text;
using DroidDesk.Windows.Contracts;
using Microsoft.Extensions.Logging;

namespace DroidDesk.Windows.Core;

/// <summary>
/// Manages the Windows Agent's ECDSA P-256 device identity, persisting the private key
/// via <see cref="ISecretStore"/> (Windows DPAPI).
/// </summary>
public sealed class WindowsDeviceIdentityService
{
    private const string PrivateKeySecretName = "device_private_key_pkcs8";
    private const string DeviceIdSecretName = "device_id";

    private readonly ISecretStore _secretStore;
    private readonly ILogger<WindowsDeviceIdentityService> _logger;
    private ECDsa? _keyPair;
    private Guid? _deviceId;

    public WindowsDeviceIdentityService(ISecretStore secretStore, ILogger<WindowsDeviceIdentityService> logger)
    {
        _secretStore = secretStore;
        _logger = logger;
    }

    public async Task<string> InitializeOrLoadPublicKeyAsync(CancellationToken cancellationToken = default)
    {
        var existingKey = await _secretStore.RetrieveSecretAsync(PrivateKeySecretName, cancellationToken);
        if (existingKey is not null)
        {
            _keyPair = ECDsa.Create();
            _keyPair.ImportPkcs8PrivateKey(existingKey, out _);
            var existingId = await _secretStore.RetrieveSecretAsync(DeviceIdSecretName, cancellationToken);
            if (existingId is not null && Guid.TryParse(Encoding.UTF8.GetString(existingId), out var parsedId))
            {
                _deviceId = parsedId;
            }
            _logger.LogInformation("Loaded existing Windows device identity");
        }
        else
        {
            _keyPair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var pkcs8 = _keyPair.ExportPkcs8PrivateKey();
            await _secretStore.StoreSecretAsync(PrivateKeySecretName, pkcs8, cancellationToken);
            _logger.LogInformation("Generated new ECDSA P-256 Windows device identity");
        }

        return Convert.ToBase64String(_keyPair.ExportSubjectPublicKeyInfo());
    }

    public async Task SetDeviceIdAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        _deviceId = deviceId;
        await _secretStore.StoreSecretAsync(DeviceIdSecretName, Encoding.UTF8.GetBytes(deviceId.ToString("D")), cancellationToken);
    }

    public Guid? GetDeviceId() => _deviceId;

    public byte[] SignData(ReadOnlySpan<byte> payload)
    {
        if (_keyPair is null)
        {
            throw new InvalidOperationException("Device identity has not been initialized.");
        }

        return _keyPair.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    public async Task<string> RotateIdentityAsync(CancellationToken cancellationToken = default)
    {
        _keyPair?.Dispose();
        _keyPair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await _secretStore.StoreSecretAsync(PrivateKeySecretName, _keyPair.ExportPkcs8PrivateKey(), cancellationToken);
        await _secretStore.DeleteSecretAsync(DeviceIdSecretName, cancellationToken);
        _deviceId = null;
        _logger.LogInformation("Rotated Windows device identity");
        return Convert.ToBase64String(_keyPair.ExportSubjectPublicKeyInfo());
    }

    public async Task RevokeLocalIdentityAsync(CancellationToken cancellationToken = default)
    {
        _keyPair?.Dispose();
        _keyPair = null;
        _deviceId = null;
        await _secretStore.DeleteSecretAsync(PrivateKeySecretName, cancellationToken);
        await _secretStore.DeleteSecretAsync(DeviceIdSecretName, cancellationToken);
        _logger.LogWarning("Revoked local Windows device identity");
    }
}
