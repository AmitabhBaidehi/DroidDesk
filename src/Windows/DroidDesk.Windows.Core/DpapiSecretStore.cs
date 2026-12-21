using System.Runtime.Versioning;
using System.Security.Cryptography;
using DroidDesk.Windows.Contracts;
using Microsoft.Extensions.Logging;

namespace DroidDesk.Windows.Core;

/// <summary>
/// Windows DPAPI-backed secret store. Secrets are encrypted per-machine/per-user and never stored in plaintext.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _storageDirectory;
    private readonly ILogger<DpapiSecretStore> _logger;

    public DpapiSecretStore(string storageDirectory, ILogger<DpapiSecretStore> logger)
    {
        _storageDirectory = storageDirectory ?? throw new ArgumentNullException(nameof(storageDirectory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        Directory.CreateDirectory(_storageDirectory);
    }

    public async Task StoreSecretAsync(string key, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
    {
        ValidateKey(key);
        var protectedBytes = ProtectedData.Protect(plaintext.ToArray(), optionalEntropy: null, DataProtectionScope.CurrentUser);
        var path = GetSecretPath(key);
        await File.WriteAllBytesAsync(path, protectedBytes, cancellationToken);
        _logger.LogInformation("Stored DPAPI-protected secret for key {SecretKey}", key);
    }

    public async Task<byte[]?> RetrieveSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        ValidateKey(key);
        var path = GetSecretPath(key);
        if (!File.Exists(path))
        {
            return null;
        }

        var protectedBytes = await File.ReadAllBytesAsync(path, cancellationToken);
        return ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }

    public Task DeleteSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        ValidateKey(key);
        var path = GetSecretPath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
            _logger.LogInformation("Deleted secret for key {SecretKey}", key);
        }

        return Task.CompletedTask;
    }

    private string GetSecretPath(string key) => Path.Combine(_storageDirectory, $"{key}.dpapi");

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || key.Contains(".."))
        {
            throw new ArgumentException("Invalid secret key.", nameof(key));
        }
    }
}
