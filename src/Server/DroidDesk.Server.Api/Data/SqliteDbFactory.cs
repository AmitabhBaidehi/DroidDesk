using Microsoft.Data.Sqlite;

namespace DroidDesk.Server.Api.Data;

/// <summary>
/// Creates SQLite connections and ensures the versioned Phase 1 schema is initialized.
/// </summary>
public sealed class SqliteDbFactory
{
    private readonly string _connectionString;

    public SqliteDbFactory(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("ControlPlaneDb")
            ?? "Data Source=droiddesk.db";
    }

    public SqliteConnection CreateConnection() => new(_connectionString);

    public async Task InitializeSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        const string sql = """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS SchemaVersion (
                Version INTEGER PRIMARY KEY,
                AppliedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Devices (
                DeviceId TEXT PRIMARY KEY,
                DeviceName TEXT NOT NULL,
                Role INTEGER NOT NULL,
                Status INTEGER NOT NULL,
                PlatformInfo TEXT NULL,
                RegisteredAtUtc TEXT NOT NULL,
                LastSeenAtUtc TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS DeviceCredentials (
                CredentialId TEXT PRIMARY KEY,
                DeviceId TEXT NOT NULL UNIQUE,
                PublicKeyBase64 TEXT NOT NULL,
                PublicKeyThumbprint TEXT NOT NULL UNIQUE,
                Algorithm TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                FOREIGN KEY (DeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS PairingSessions (
                PairingSessionId TEXT PRIMARY KEY,
                TargetDeviceId TEXT NOT NULL,
                InitiatorDeviceId TEXT NULL,
                ChallengeTokenHash TEXT NOT NULL UNIQUE,
                Status TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                ExpiresAtUtc TEXT NOT NULL,
                CompletedAtUtc TEXT NULL,
                FOREIGN KEY (TargetDeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS DeviceHeartbeats (
                DeviceId TEXT PRIMARY KEY,
                Hostname TEXT NOT NULL,
                WindowsVersion TEXT NOT NULL,
                AgentVersion TEXT NOT NULL,
                SystemSummaryJson TEXT NOT NULL,
                ReceivedAtUtc TEXT NOT NULL,
                FOREIGN KEY (DeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS AuditEvents (
                EventId TEXT PRIMARY KEY,
                EventType TEXT NOT NULL,
                ActorDeviceId TEXT NULL,
                CorrelationId TEXT NOT NULL,
                Summary TEXT NOT NULL,
                OccurredAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS AuthNonces (
                DeviceId TEXT NOT NULL,
                Nonce TEXT NOT NULL,
                ExpiresAtUtc TEXT NOT NULL,
                PRIMARY KEY (DeviceId, Nonce)
            );

            CREATE TABLE IF NOT EXISTS RemoteSessions (
                SessionId TEXT PRIMARY KEY,
                ClientDeviceId TEXT NOT NULL,
                TargetDeviceId TEXT NOT NULL,
                State INTEGER NOT NULL,
                CapabilitiesJson TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                ExpiresAtUtc TEXT NOT NULL,
                TerminatedAtUtc TEXT NULL,
                FOREIGN KEY (ClientDeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE,
                FOREIGN KEY (TargetDeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_Devices_Status ON Devices(Status);
            CREATE INDEX IF NOT EXISTS IX_PairingSessions_Target ON PairingSessions(TargetDeviceId);
            CREATE INDEX IF NOT EXISTS IX_AuditEvents_OccurredAt ON AuditEvents(OccurredAtUtc);

            INSERT OR IGNORE INTO SchemaVersion (Version, AppliedAtUtc)
            VALUES (1, @now);
            """;

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);

        await ApplyMigrationsAsync(conn, cancellationToken);
    }

    public async Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersion";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task ApplyMigrationsAsync(SqliteConnection conn, CancellationToken cancellationToken)
    {
        await using var verCmd = conn.CreateCommand();
        verCmd.CommandText = "SELECT COALESCE(MAX(Version), 1) FROM SchemaVersion";
        var currentVersion = Convert.ToInt32(await verCmd.ExecuteScalarAsync(cancellationToken));

        if (currentVersion < 2)
        {
            await using var tx = await conn.BeginTransactionAsync(cancellationToken);
            await using var m2 = conn.CreateCommand();
            m2.Transaction = (SqliteTransaction)tx;
            m2.CommandText = """
                CREATE TABLE IF NOT EXISTS WireGuardPeers (
                    PeerId TEXT PRIMARY KEY,
                    DeviceId TEXT NOT NULL UNIQUE,
                    PublicKey TEXT NOT NULL UNIQUE,
                    AssignedIpCidr TEXT NOT NULL UNIQUE,
                    IsRevoked INTEGER NOT NULL DEFAULT 0,
                    CreatedAtUtc TEXT NOT NULL,
                    FOREIGN KEY (DeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE
                );
                INSERT OR IGNORE INTO SchemaVersion (Version, AppliedAtUtc) VALUES (2, @now);
                """;
            m2.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
            await m2.ExecuteNonQueryAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }

        if (currentVersion < 3)
        {
            await using var tx = await conn.BeginTransactionAsync(cancellationToken);
            await using var m3 = conn.CreateCommand();
            m3.Transaction = (SqliteTransaction)tx;
            m3.CommandText = """
                CREATE TABLE IF NOT EXISTS TelemetryHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    DeviceId TEXT NOT NULL,
                    CapturedAtUtc TEXT NOT NULL,
                    CpuPercent REAL NOT NULL,
                    MemoryPercent REAL NOT NULL,
                    DiskPercent REAL NOT NULL,
                    DownloadBytesPerSec REAL NOT NULL,
                    UploadBytesPerSec REAL NOT NULL,
                    FOREIGN KEY (DeviceId) REFERENCES Devices(DeviceId) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS IX_TelemetryHistory_DeviceTime ON TelemetryHistory(DeviceId, CapturedAtUtc);
                INSERT OR IGNORE INTO SchemaVersion (Version, AppliedAtUtc) VALUES (3, @now);
                """;
            m3.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
            await m3.ExecuteNonQueryAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
    }

    public async Task BackupDatabaseAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "VACUUM INTO @dest";
        cmd.Parameters.AddWithValue("@dest", destinationPath);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> ValidateBackupIntegrityAsync(string backupPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(backupPath))
        {
            return false;
        }

        try
        {
            await using var conn = new SqliteConnection($"Data Source={backupPath};Mode=ReadOnly");
            await conn.OpenAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check";
            var result = (await cmd.ExecuteScalarAsync(cancellationToken))?.ToString();
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public async Task RestoreDatabaseAsync(string backupPath, CancellationToken cancellationToken = default)
    {
        if (!await ValidateBackupIntegrityAsync(backupPath, cancellationToken))
        {
            throw new InvalidDataException("Backup file failed SQLite integrity_check; restore aborted.");
        }

        var builder = new SqliteConnectionStringBuilder(_connectionString);
        var targetPath = builder.DataSource;
        SqliteConnection.ClearAllPools();
        File.Copy(backupPath, targetPath, overwrite: true);
    }
}
