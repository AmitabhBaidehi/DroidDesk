using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Contracts;

namespace DroidDesk.Server.Api.Services;

/// <summary>
/// SQLite implementation of <see cref="IDeviceRepository"/> and <see cref="IAuditLogger"/>.
/// Never stores private keys.
/// </summary>
public sealed class SqliteDeviceRepository : IDeviceRepository, IAuditLogger
{
    private readonly SqliteDbFactory _dbFactory;

    public SqliteDeviceRepository(SqliteDbFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public Task InitializeSchemaAsync(CancellationToken cancellationToken = default) =>
        _dbFactory.InitializeSchemaAsync(cancellationToken);

    public async Task<DeviceSummaryDto?> GetDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT d.DeviceId, d.DeviceName, d.Role, d.Status, c.PublicKeyThumbprint, d.LastSeenAtUtc
            FROM Devices d
            INNER JOIN DeviceCredentials c ON c.DeviceId = d.DeviceId
            WHERE d.DeviceId = @id
            """;
        cmd.Parameters.AddWithValue("@id", deviceId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new DeviceSummaryDto
        {
            DeviceId = Guid.Parse(reader.GetString(0)),
            DeviceName = reader.GetString(1),
            Role = (DeviceRole)reader.GetInt32(2),
            Status = (DeviceStatus)reader.GetInt32(3),
            PublicKeyThumbprint = reader.GetString(4),
            LastSeenAtUtc = reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5))
        };
    }

    public async Task<IReadOnlyList<DeviceSummaryDto>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT d.DeviceId, d.DeviceName, d.Role, d.Status, c.PublicKeyThumbprint, d.LastSeenAtUtc
            FROM Devices d
            INNER JOIN DeviceCredentials c ON c.DeviceId = d.DeviceId
            ORDER BY d.RegisteredAtUtc DESC
            """;

        var list = new List<DeviceSummaryDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new DeviceSummaryDto
            {
                DeviceId = Guid.Parse(reader.GetString(0)),
                DeviceName = reader.GetString(1),
                Role = (DeviceRole)reader.GetInt32(2),
                Status = (DeviceStatus)reader.GetInt32(3),
                PublicKeyThumbprint = reader.GetString(4),
                LastSeenAtUtc = reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5))
            });
        }

        return list;
    }

    public async Task<bool> ExistsByThumbprintAsync(string publicKeyThumbprint, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM DeviceCredentials WHERE PublicKeyThumbprint = @thumbprint";
        cmd.Parameters.AddWithValue("@thumbprint", publicKeyThumbprint);
        var count = Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken));
        return count > 0;
    }

    public async Task InsertDeviceAsync(
        Guid deviceId,
        string deviceName,
        DeviceRole role,
        DeviceStatus status,
        string publicKeyBase64,
        string publicKeyThumbprint,
        string? platformInfo,
        DateTimeOffset registeredAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
            cmd.CommandText = """
                INSERT INTO Devices (DeviceId, DeviceName, Role, Status, PlatformInfo, RegisteredAtUtc)
                VALUES (@id, @name, @role, @status, @platform, @regAt)
                """;
            cmd.Parameters.AddWithValue("@id", deviceId.ToString());
            cmd.Parameters.AddWithValue("@name", deviceName);
            cmd.Parameters.AddWithValue("@role", (int)role);
            cmd.Parameters.AddWithValue("@status", (int)status);
            cmd.Parameters.AddWithValue("@platform", (object?)platformInfo ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@regAt", registeredAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
            cmd.CommandText = """
                INSERT INTO DeviceCredentials (CredentialId, DeviceId, PublicKeyBase64, PublicKeyThumbprint, Algorithm, CreatedAtUtc)
                VALUES (@credId, @id, @pubKey, @thumbprint, 'ECDSA-P256', @regAt)
                """;
            cmd.Parameters.AddWithValue("@credId", Guid.NewGuid().ToString());
            cmd.Parameters.AddWithValue("@id", deviceId.ToString());
            cmd.Parameters.AddWithValue("@pubKey", publicKeyBase64);
            cmd.Parameters.AddWithValue("@thumbprint", publicKeyThumbprint);
            cmd.Parameters.AddWithValue("@regAt", registeredAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<string?> GetPublicKeyBase64Async(Guid deviceId, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.PublicKeyBase64
            FROM DeviceCredentials c
            INNER JOIN Devices d ON d.DeviceId = c.DeviceId
            WHERE c.DeviceId = @id AND d.Status != @revoked
            """;
        cmd.Parameters.AddWithValue("@id", deviceId.ToString());
        cmd.Parameters.AddWithValue("@revoked", (int)DeviceStatus.Revoked);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result as string;
    }

    public async Task<bool> UpdateDeviceStatusAsync(Guid deviceId, DeviceStatus status, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Devices SET Status = @status WHERE DeviceId = @id";
        cmd.Parameters.AddWithValue("@status", (int)status);
        cmd.Parameters.AddWithValue("@id", deviceId.ToString());
        var rows = await cmd.ExecuteNonQueryAsync(cancellationToken);
        return rows > 0;
    }

    public async Task LogEventAsync(
        string eventType,
        Guid? actorDeviceId,
        string correlationId,
        string summary,
        CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AuditEvents (EventId, EventType, ActorDeviceId, CorrelationId, Summary, OccurredAtUtc)
            VALUES (@id, @type, @actor, @corr, @summary, @at)
            """;
        cmd.Parameters.AddWithValue("@id", Guid.NewGuid().ToString());
        cmd.Parameters.AddWithValue("@type", eventType);
        cmd.Parameters.AddWithValue("@actor", actorDeviceId?.ToString() ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@corr", correlationId);
        cmd.Parameters.AddWithValue("@summary", summary);
        cmd.Parameters.AddWithValue("@at", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
