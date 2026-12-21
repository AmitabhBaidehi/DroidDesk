using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Api.Services;
using DroidDesk.Server.Contracts;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DroidDesk.Integration.Tests;

public sealed class Phase5SecurityAndPersistenceTests
{
    [Fact]
    public async Task SqliteMigrations_Backup_WireGuard_And_SessionAuth_WorkEndToEnd()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"droiddesk_p52_{Guid.NewGuid():N}.db");
        var backupPath = Path.Combine(Path.GetTempPath(), $"droiddesk_p52_backup_{Guid.NewGuid():N}.db");

        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ControlPlaneDb"] = $"Data Source={dbPath}"
                })
                .Build();

            var dbFactory = new SqliteDbFactory(config);
            await dbFactory.InitializeSchemaAsync();

            // 1. Verify v1 -> v2 -> v3 migrations
            var version = await dbFactory.GetSchemaVersionAsync();
            Assert.Equal(3, version);

            // 2. Verify WireGuard peer allocation & revocation
            var repo = new SqliteDeviceRepository(dbFactory);
            var devId = Guid.NewGuid();
            await repo.InsertDeviceAsync(devId, "WG-WIN-01", DeviceRole.WindowsAgent, DeviceStatus.Paired,
                "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "thumb1", "Windows 11", DateTimeOffset.UtcNow);

            var wg = new WireGuardPeerService(dbFactory, repo);
            var peer = await wg.RegisterPeerAsync(devId, "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=");
            Assert.Equal("10.66.0.10/32", peer.AssignedIpCidr);
            Assert.True(await wg.RevokePeerAsync(devId));

            // 3. Verify unauthorized third-party device is rejected by ISessionAuthorizationService
            var sessionMgr = new SessionManagerService(dbFactory, repo, repo);
            var unauthorizedDeviceId = Guid.NewGuid();
            Assert.False(await sessionMgr.IsDeviceAuthorizedForSessionAsync(unauthorizedDeviceId, Guid.NewGuid()));

            // 4. Verify WAL-safe VACUUM INTO backup & restore
            await dbFactory.BackupDatabaseAsync(backupPath);
            Assert.True(await dbFactory.ValidateBackupIntegrityAsync(backupPath));
            await dbFactory.RestoreDatabaseAsync(backupPath);

            // 5. Verify corrupt backup is rejected
            var corruptPath = Path.Combine(Path.GetTempPath(), $"corrupt_{Guid.NewGuid():N}.db");
            await File.WriteAllTextAsync(corruptPath, "not-a-sqlite-db");
            Assert.False(await dbFactory.ValidateBackupIntegrityAsync(corruptPath));
            await Assert.ThrowsAsync<InvalidDataException>(() => dbFactory.RestoreDatabaseAsync(corruptPath));
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(corruptPath);

            // 6. Verify WireGuard client config template never contains server private keys
            var cfgText = WireGuardPeerService.GenerateClientConfigTemplate(peer, "vpn.example.com", "SERVER_PUB_KEY");
            Assert.Contains("<CLIENT_LOCAL_PRIVATE_KEY>", cfgText);
            Assert.Contains("10.66.0.10/32", cfgText);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
        }
    }
}
