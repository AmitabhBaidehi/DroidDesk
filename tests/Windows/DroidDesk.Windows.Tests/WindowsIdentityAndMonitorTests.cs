using DroidDesk.Windows.Contracts;
using DroidDesk.Windows.Core;
using DroidDesk.Windows.Monitoring;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class WindowsIdentityAndMonitorTests
{
    private sealed class InMemorySecretStore : ISecretStore
    {
        private readonly Dictionary<string, byte[]> _store = new();
        public Task StoreSecretAsync(string key, ReadOnlyMemory<byte> plaintext, CancellationToken ct = default)
        {
            _store[key] = plaintext.ToArray();
            return Task.CompletedTask;
        }
        public Task<byte[]?> RetrieveSecretAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(_store.TryGetValue(key, out var val) ? val : null);
        public Task DeleteSecretAsync(string key, CancellationToken ct = default)
        {
            _store.Remove(key);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task WindowsDeviceIdentityService_GeneratesPersistsAndRotatesKeys()
    {
        var store = new InMemorySecretStore();
        var service = new WindowsDeviceIdentityService(store, NullLogger<WindowsDeviceIdentityService>.Instance);

        var pub1 = await service.InitializeOrLoadPublicKeyAsync();
        Assert.False(string.IsNullOrWhiteSpace(pub1));

        var sig = service.SignData("hello"u8);
        Assert.NotEmpty(sig);

        var pub2 = await service.RotateIdentityAsync();
        Assert.NotEqual(pub1, pub2);
    }

    [Fact]
    public async Task SystemMonitorService_ReturnsValidMemoryAndDiskMetrics()
    {
        var monitor = new SystemMonitorService();
        var summary = await monitor.GetSystemSummaryAsync();

        Assert.True(summary.TotalMemoryBytes > 0);
        Assert.NotEmpty(summary.Disks);
    }
}
