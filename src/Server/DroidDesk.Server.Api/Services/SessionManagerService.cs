using System.Text.Json;
using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Contracts;
using Microsoft.Data.Sqlite;

namespace DroidDesk.Server.Api.Services;

/// <summary>
/// Manages remote desktop sessions with single-active-session-per-target enforcement,
/// expiration, explicit termination, and audit logging.
/// </summary>
public sealed class SessionManagerService : ISessionManager, ISessionAuthorizationService
{
    private readonly SqliteDbFactory _dbFactory;
    private readonly IDeviceRepository _deviceRepository;
    private readonly IAuditLogger _audit;

    public SessionManagerService(
        SqliteDbFactory dbFactory,
        IDeviceRepository deviceRepository,
        IAuditLogger audit)
    {
        _dbFactory = dbFactory;
        _deviceRepository = deviceRepository;
        _audit = audit;
    }

    public async Task<CreateSessionResponse> CreateSessionAsync(
        Guid clientDeviceId,
        CreateSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _deviceRepository.GetDeviceAsync(clientDeviceId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Client device not found.");
        var target = await _deviceRepository.GetDeviceAsync(request.TargetWindowsDeviceId, cancellationToken)
            ?? throw new InvalidOperationException("Target Windows device not found.");

        if (client.Status != DeviceStatus.Paired || target.Status != DeviceStatus.Paired)
        {
            throw new UnauthorizedAccessException("Both client and target devices must be paired and active.");
        }

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddHours(1);
        var sessionId = Guid.NewGuid();

        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        // Enforce single active remote desktop session per Windows device
        await using (var checkCmd = conn.CreateCommand())
        {
            checkCmd.Transaction = (SqliteTransaction)tx;
            checkCmd.CommandText = """
                SELECT COUNT(1) FROM RemoteSessions
                WHERE TargetDeviceId = @target AND State != @terminated AND ExpiresAtUtc > @now
                """;
            checkCmd.Parameters.AddWithValue("@target", request.TargetWindowsDeviceId.ToString("D"));
            checkCmd.Parameters.AddWithValue("@terminated", (int)SessionState.Terminated);
            checkCmd.Parameters.AddWithValue("@now", now.ToString("O"));
            var activeCount = Convert.ToInt64(await checkCmd.ExecuteScalarAsync(cancellationToken));
            if (activeCount > 0)
            {
                throw new InvalidOperationException("Target Windows device already has an active remote session.");
            }
        }

        await using (var insertCmd = conn.CreateCommand())
        {
            insertCmd.Transaction = (SqliteTransaction)tx;
            insertCmd.CommandText = """
                INSERT INTO RemoteSessions (SessionId, ClientDeviceId, TargetDeviceId, State, CapabilitiesJson, CreatedAtUtc, ExpiresAtUtc)
                VALUES (@sid, @client, @target, @state, @caps, @created, @expires)
                """;
            insertCmd.Parameters.AddWithValue("@sid", sessionId.ToString("D"));
            insertCmd.Parameters.AddWithValue("@client", clientDeviceId.ToString("D"));
            insertCmd.Parameters.AddWithValue("@target", request.TargetWindowsDeviceId.ToString("D"));
            insertCmd.Parameters.AddWithValue("@state", (int)SessionState.Active);
            insertCmd.Parameters.AddWithValue("@caps", JsonSerializer.Serialize(request.RequestedCapabilities));
            insertCmd.Parameters.AddWithValue("@created", now.ToString("O"));
            insertCmd.Parameters.AddWithValue("@expires", expiresAt.ToString("O"));
            await insertCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);

        await _audit.LogEventAsync("session.created", clientDeviceId, sessionId.ToString("N"),
            $"Created remote session {sessionId} for target {request.TargetWindowsDeviceId}", cancellationToken);

        return new CreateSessionResponse
        {
            SessionId = sessionId,
            State = SessionState.Active,
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAt
        };
    }

    public async Task<SessionStatusDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT SessionId, ClientDeviceId, TargetDeviceId, State, CreatedAtUtc, TerminatedAtUtc
            FROM RemoteSessions
            WHERE SessionId = @sid
            """;
        cmd.Parameters.AddWithValue("@sid", sessionId.ToString("D"));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new SessionStatusDto
        {
            SessionId = Guid.Parse(reader.GetString(0)),
            ClientDeviceId = Guid.Parse(reader.GetString(1)),
            TargetDeviceId = Guid.Parse(reader.GetString(2)),
            State = (SessionState)reader.GetInt32(3),
            CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(4)),
            TerminatedAtUtc = reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5))
        };
    }

    public async Task<bool> TerminateSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE RemoteSessions
            SET State = @terminated, TerminatedAtUtc = @now
            WHERE SessionId = @sid AND State != @terminated
            """;
        cmd.Parameters.AddWithValue("@terminated", (int)SessionState.Terminated);
        cmd.Parameters.AddWithValue("@now", now.ToString("O"));
        cmd.Parameters.AddWithValue("@sid", sessionId.ToString("D"));
        var rows = await cmd.ExecuteNonQueryAsync(cancellationToken);

        if (rows > 0)
        {
            await _audit.LogEventAsync("session.terminated", null, sessionId.ToString("N"),
                $"Terminated remote session {sessionId}", cancellationToken);
        }

        return rows > 0;
    }

    public async Task<bool> IsDeviceAuthorizedForSessionAsync(
        Guid deviceId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(1)
            FROM RemoteSessions s
            INNER JOIN Devices d ON d.DeviceId = @deviceId
            WHERE s.SessionId = @sid
              AND (s.ClientDeviceId = @deviceId OR s.TargetDeviceId = @deviceId)
              AND s.State != @terminated
              AND s.ExpiresAtUtc > @now
              AND d.Status != @revoked
            """;
        cmd.Parameters.AddWithValue("@sid", sessionId.ToString("D"));
        cmd.Parameters.AddWithValue("@deviceId", deviceId.ToString("D"));
        cmd.Parameters.AddWithValue("@terminated", (int)SessionState.Terminated);
        cmd.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@revoked", (int)DeviceStatus.Revoked);

        var count = Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken));
        return count > 0;
    }
}
