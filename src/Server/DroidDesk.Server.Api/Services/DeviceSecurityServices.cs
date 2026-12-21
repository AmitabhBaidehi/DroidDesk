using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Contracts;
using Microsoft.Data.Sqlite;

namespace DroidDesk.Server.Api.Services;

public sealed class DeviceIdentityService : IDeviceIdentityService
{
    private readonly IDeviceRepository _repository;
    private readonly IAuditLogger _audit;

    public DeviceIdentityService(IDeviceRepository repository, IAuditLogger audit)
    {
        _repository = repository;
        _audit = audit;
    }

    public async Task<RegisterDeviceResponse> RegisterAsync(RegisterDeviceRequest request, CancellationToken cancellationToken = default)
    {
        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(request.PublicKeyBase64);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(keyBytes, out _);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            throw new ArgumentException("PublicKeyBase64 must be a valid Base64-encoded SubjectPublicKeyInfo ECDSA public key.", nameof(request));
        }

        var thumbprint = Convert.ToHexString(SHA256.HashData(keyBytes)).ToLowerInvariant();
        if (await _repository.ExistsByThumbprintAsync(thumbprint, cancellationToken))
        {
            throw new InvalidOperationException("A device with this public key is already registered.");
        }

        var deviceId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await _repository.InsertDeviceAsync(
            deviceId,
            request.DeviceName,
            request.Role,
            DeviceStatus.PendingPairing,
            request.PublicKeyBase64,
            thumbprint,
            request.PlatformInfo,
            now,
            cancellationToken);

        await _audit.LogEventAsync("device.registered", deviceId, deviceId.ToString("N"),
            $"Registered {request.Role} '{request.DeviceName}'", cancellationToken);

        return new RegisterDeviceResponse
        {
            DeviceId = deviceId,
            Status = DeviceStatus.PendingPairing,
            RegisteredAtUtc = now
        };
    }

    public Task<IReadOnlyList<DeviceSummaryDto>> ListDevicesAsync(CancellationToken cancellationToken = default) =>
        _repository.ListDevicesAsync(cancellationToken);

    public Task<DeviceSummaryDto?> GetDeviceAsync(Guid deviceId, CancellationToken cancellationToken = default) =>
        _repository.GetDeviceAsync(deviceId, cancellationToken);

    public async Task<bool> RevokeDeviceAsync(Guid deviceId, RevokeDeviceRequest request, CancellationToken cancellationToken = default)
    {
        var updated = await _repository.UpdateDeviceStatusAsync(deviceId, DeviceStatus.Revoked, cancellationToken);
        if (updated)
        {
            await _audit.LogEventAsync("device.revoked", deviceId, deviceId.ToString("N"),
                $"Device revoked: {request.Reason}", cancellationToken);
        }
        return updated;
    }
}

public sealed class DeviceAuthenticationService : IDeviceAuthenticationService
{
    private readonly IDeviceRepository _repository;

    public DeviceAuthenticationService(IDeviceRepository repository)
    {
        _repository = repository;
    }

    public async Task<bool> VerifySignatureAsync(
        Guid deviceId,
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> signature,
        CancellationToken cancellationToken = default)
    {
        var publicKeyBase64 = await _repository.GetPublicKeyBase64Async(deviceId, cancellationToken);
        if (string.IsNullOrWhiteSpace(publicKeyBase64))
        {
            return false;
        }

        try
        {
            var keyBytes = Convert.FromBase64String(publicKeyBase64);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(keyBytes, out _);
            return ecdsa.VerifyData(payload.Span, signature.Span, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }
}

public sealed class DevicePairingService
{
    private readonly SqliteDbFactory _dbFactory;
    private readonly IDeviceAuthenticationService _auth;
    private readonly IAuditLogger _audit;
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> _rateLimits = new();

    public DevicePairingService(SqliteDbFactory dbFactory, IDeviceAuthenticationService auth, IAuditLogger audit)
    {
        _dbFactory = dbFactory;
        _auth = auth;
        _audit = audit;
    }

    public async Task<CreatePairingChallengeResponse> CreateChallengeAsync(
        Guid targetDeviceId,
        int ttlSeconds,
        CancellationToken cancellationToken = default)
    {
        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var challengeToken = Convert.ToBase64String(tokenBytes);
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(challengeToken))).ToLowerInvariant();

        var sessionId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddSeconds(ttlSeconds);

        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO PairingSessions (PairingSessionId, TargetDeviceId, ChallengeTokenHash, Status, CreatedAtUtc, ExpiresAtUtc)
            VALUES (@sid, @target, @hash, 'Pending', @created, @expires)
            """;
        cmd.Parameters.AddWithValue("@sid", sessionId.ToString());
        cmd.Parameters.AddWithValue("@target", targetDeviceId.ToString());
        cmd.Parameters.AddWithValue("@hash", tokenHash);
        cmd.Parameters.AddWithValue("@created", now.ToString("O"));
        cmd.Parameters.AddWithValue("@expires", expiresAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);

        await _audit.LogEventAsync("pairing.challenge_created", targetDeviceId, sessionId.ToString("N"),
            "Created single-use pairing challenge", cancellationToken);

        return new CreatePairingChallengeResponse
        {
            PairingSessionId = sessionId,
            ChallengeToken = challengeToken,
            ExpiresAtUtc = expiresAt
        };
    }

    public async Task<InitiatePairingResponse> InitiatePairingAsync(
        Guid initiatorDeviceId,
        InitiatePairingRequest request,
        CancellationToken cancellationToken = default)
    {
        EnforceRateLimit(request.TargetDeviceId);

        byte[] sigBytes;
        try
        {
            sigBytes = Convert.FromBase64String(request.InitiatorSignatureBase64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("Invalid signature encoding.");
        }

        var tokenBytes = Encoding.UTF8.GetBytes(request.ChallengeToken);
        if (!await _auth.VerifySignatureAsync(initiatorDeviceId, tokenBytes, sigBytes, cancellationToken))
        {
            await _audit.LogEventAsync("pairing.auth_failed", initiatorDeviceId, request.TargetDeviceId.ToString("N"),
                "Initiator signature verification failed", cancellationToken);
            throw new UnauthorizedAccessException("Initiator proof-of-possession signature is invalid.");
        }

        var tokenHash = Convert.ToHexString(SHA256.HashData(tokenBytes)).ToLowerInvariant();
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT PairingSessionId, Status, ExpiresAtUtc
            FROM PairingSessions
            WHERE TargetDeviceId = @target AND ChallengeTokenHash = @hash
            """;
        cmd.Parameters.AddWithValue("@target", request.TargetDeviceId.ToString());
        cmd.Parameters.AddWithValue("@hash", tokenHash);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("Pairing challenge not found.");
        }

        var sessionId = Guid.Parse(reader.GetString(0));
        var status = reader.GetString(1);
        var expiresAt = DateTimeOffset.Parse(reader.GetString(2));
        await reader.CloseAsync();

        if (!string.Equals(status, "Pending", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Pairing challenge has already been consumed.");
        }

        if (DateTimeOffset.UtcNow > expiresAt)
        {
            throw new InvalidOperationException("Pairing challenge has expired.");
        }

        await using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText = """
            UPDATE PairingSessions
            SET InitiatorDeviceId = @init, Status = 'AwaitingApproval'
            WHERE PairingSessionId = @sid AND Status = 'Pending'
            """;
        updateCmd.Parameters.AddWithValue("@init", initiatorDeviceId.ToString());
        updateCmd.Parameters.AddWithValue("@sid", sessionId.ToString());
        var rows = await updateCmd.ExecuteNonQueryAsync(cancellationToken);
        if (rows == 0)
        {
            throw new InvalidOperationException("Pairing challenge was concurrently consumed.");
        }

        await _audit.LogEventAsync("pairing.initiated", initiatorDeviceId, sessionId.ToString("N"),
            $"Initiated pairing with {request.TargetDeviceId}", cancellationToken);

        return new InitiatePairingResponse
        {
            PairingSessionId = sessionId,
            TargetDeviceId = request.TargetDeviceId,
            Status = "AwaitingApproval",
            ExpiresAtUtc = expiresAt
        };
    }

    public async Task<ApprovePairingResponse> ApprovePairingAsync(
        Guid targetDeviceId,
        ApprovePairingRequest request,
        CancellationToken cancellationToken = default)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(request.PairingSessionId.ToString("D"));
        byte[] sigBytes;
        try
        {
            sigBytes = Convert.FromBase64String(request.TargetSignatureBase64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("Invalid signature encoding.");
        }

        if (!await _auth.VerifySignatureAsync(targetDeviceId, payloadBytes, sigBytes, cancellationToken))
        {
            await _audit.LogEventAsync("pairing.auth_failed", targetDeviceId, request.PairingSessionId.ToString("N"),
                "Target signature verification failed", cancellationToken);
            throw new UnauthorizedAccessException("Target proof-of-possession signature is invalid.");
        }

        var now = DateTimeOffset.UtcNow;
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        Guid? initiatorId = null;
        await using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.Transaction = (SqliteTransaction)tx;
            selectCmd.CommandText = """
                SELECT InitiatorDeviceId, Status, ExpiresAtUtc
                FROM PairingSessions
                WHERE PairingSessionId = @sid AND TargetDeviceId = @target
                """;
            selectCmd.Parameters.AddWithValue("@sid", request.PairingSessionId.ToString());
            selectCmd.Parameters.AddWithValue("@target", targetDeviceId.ToString());

            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("Pairing session not found.");
            }

            if (!reader.IsDBNull(0))
            {
                initiatorId = Guid.Parse(reader.GetString(0));
            }

            var status = reader.GetString(1);
            var expiresAt = DateTimeOffset.Parse(reader.GetString(2));
            if (!string.Equals(status, "AwaitingApproval", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Pairing session is not awaiting approval.");
            }
            if (now > expiresAt)
            {
                throw new InvalidOperationException("Pairing session has expired.");
            }
        }

        var newStatus = request.Approved ? "Completed" : "Rejected";
        await using (var updateSession = conn.CreateCommand())
        {
            updateSession.Transaction = (SqliteTransaction)tx;
            updateSession.CommandText = """
                UPDATE PairingSessions
                SET Status = @status, CompletedAtUtc = @completed
                WHERE PairingSessionId = @sid
                """;
            updateSession.Parameters.AddWithValue("@status", newStatus);
            updateSession.Parameters.AddWithValue("@completed", now.ToString("O"));
            updateSession.Parameters.AddWithValue("@sid", request.PairingSessionId.ToString());
            await updateSession.ExecuteNonQueryAsync(cancellationToken);
        }

        if (request.Approved && initiatorId.HasValue)
        {
            await using var updateDevices = conn.CreateCommand();
            updateDevices.Transaction = (SqliteTransaction)tx;
            updateDevices.CommandText = """
                UPDATE Devices SET Status = @paired
                WHERE DeviceId IN (@target, @init) AND Status != @revoked
                """;
            updateDevices.Parameters.AddWithValue("@paired", (int)DeviceStatus.Paired);
            updateDevices.Parameters.AddWithValue("@target", targetDeviceId.ToString());
            updateDevices.Parameters.AddWithValue("@init", initiatorId.Value.ToString());
            updateDevices.Parameters.AddWithValue("@revoked", (int)DeviceStatus.Revoked);
            await updateDevices.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);

        await _audit.LogEventAsync(
            request.Approved ? "pairing.approved" : "pairing.rejected",
            targetDeviceId,
            request.PairingSessionId.ToString("N"),
            $"Pairing {newStatus} for session {request.PairingSessionId}",
            cancellationToken);

        return new ApprovePairingResponse
        {
            PairingSessionId = request.PairingSessionId,
            Paired = request.Approved,
            CompletedAtUtc = now
        };
    }

    private void EnforceRateLimit(Guid targetDeviceId)
    {
        var queue = _rateLimits.GetOrAdd(targetDeviceId, _ => new Queue<DateTimeOffset>());
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
        lock (queue)
        {
            while (queue.Count > 0 && queue.Peek() < cutoff)
            {
                queue.Dequeue();
            }

            if (queue.Count >= 10)
            {
                throw new InvalidOperationException("Too many pairing attempts. Please wait before retrying.");
            }

            queue.Enqueue(DateTimeOffset.UtcNow);
        }
    }
}

public sealed class DeviceHeartbeatService : IDeviceHeartbeatService
{
    private readonly SqliteDbFactory _dbFactory;

    public DeviceHeartbeatService(SqliteDbFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<DeviceHeartbeatResponse> RecordHeartbeatAsync(
        Guid deviceId,
        DeviceHeartbeatRequest request,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var summaryJson = JsonSerializer.Serialize(request.SystemSummary);

        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = (SqliteTransaction)tx;
            cmd.CommandText = """
                INSERT INTO DeviceHeartbeats (DeviceId, Hostname, WindowsVersion, AgentVersion, SystemSummaryJson, ReceivedAtUtc)
                VALUES (@id, @host, @win, @agent, @json, @at)
                ON CONFLICT(DeviceId) DO UPDATE SET
                    Hostname = excluded.Hostname,
                    WindowsVersion = excluded.WindowsVersion,
                    AgentVersion = excluded.AgentVersion,
                    SystemSummaryJson = excluded.SystemSummaryJson,
                    ReceivedAtUtc = excluded.ReceivedAtUtc
                """;
            cmd.Parameters.AddWithValue("@id", deviceId.ToString());
            cmd.Parameters.AddWithValue("@host", request.Hostname);
            cmd.Parameters.AddWithValue("@win", request.WindowsVersion);
            cmd.Parameters.AddWithValue("@agent", request.AgentVersion);
            cmd.Parameters.AddWithValue("@json", summaryJson);
            cmd.Parameters.AddWithValue("@at", now.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var updateSeen = conn.CreateCommand())
        {
            updateSeen.Transaction = (SqliteTransaction)tx;
            updateSeen.CommandText = "UPDATE Devices SET LastSeenAtUtc = @at WHERE DeviceId = @id";
            updateSeen.Parameters.AddWithValue("@at", now.ToString("O"));
            updateSeen.Parameters.AddWithValue("@id", deviceId.ToString());
            await updateSeen.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);

        return new DeviceHeartbeatResponse
        {
            DeviceId = deviceId,
            ReceivedAtUtc = now
        };
    }

    public async Task<DeviceStatusDetailDto?> GetDeviceStatusAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT d.DeviceId, d.DeviceName, d.Role, d.Status,
                   h.Hostname, h.WindowsVersion, h.AgentVersion, h.SystemSummaryJson, h.ReceivedAtUtc
            FROM Devices d
            LEFT JOIN DeviceHeartbeats h ON h.DeviceId = d.DeviceId
            WHERE d.DeviceId = @id
            """;
        cmd.Parameters.AddWithValue("@id", deviceId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        DateTimeOffset? lastHeartbeat = reader.IsDBNull(8) ? null : DateTimeOffset.Parse(reader.GetString(8));
        var isOnline = lastHeartbeat.HasValue && (DateTimeOffset.UtcNow - lastHeartbeat.Value) < TimeSpan.FromMinutes(2);
        SystemSummaryDto? summary = reader.IsDBNull(7)
            ? null
            : JsonSerializer.Deserialize<SystemSummaryDto>(reader.GetString(7));

        return new DeviceStatusDetailDto
        {
            DeviceId = Guid.Parse(reader.GetString(0)),
            DeviceName = reader.GetString(1),
            Role = (DeviceRole)reader.GetInt32(2),
            Status = (DeviceStatus)reader.GetInt32(3),
            IsOnline = isOnline,
            Hostname = reader.IsDBNull(4) ? null : reader.GetString(4),
            WindowsVersion = reader.IsDBNull(5) ? null : reader.GetString(5),
            AgentVersion = reader.IsDBNull(6) ? null : reader.GetString(6),
            LastHeartbeatUtc = lastHeartbeat,
            LatestSystemSummary = summary
        };
    }
}
