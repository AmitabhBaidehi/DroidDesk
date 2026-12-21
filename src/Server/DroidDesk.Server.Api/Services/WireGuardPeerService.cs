using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Contracts;

namespace DroidDesk.Server.Api.Services;

public sealed record WireGuardPeerDto(Guid PeerId, Guid DeviceId, string PublicKey, string AssignedIpCidr, bool IsRevoked);

public interface IWireGuardInterfaceProvider
{
    Task ApplyPeerAsync(string publicKey, string allowedIpCidr, CancellationToken cancellationToken = default);
    Task RemovePeerAsync(string publicKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages WireGuard peer registration, unique /32 IP allocation, revocation, and config templates.
/// Never stores or exposes WireGuard private keys.
/// </summary>
public sealed class WireGuardPeerService
{
    private readonly SqliteDbFactory _dbFactory;
    private readonly IAuditLogger _audit;

    public WireGuardPeerService(SqliteDbFactory dbFactory, IAuditLogger audit)
    {
        _dbFactory = dbFactory;
        _audit = audit;
    }

    public async Task<WireGuardPeerDto> RegisterPeerAsync(Guid deviceId, string publicKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(publicKey) || publicKey.Length < 32)
        {
            throw new ArgumentException("Invalid WireGuard public key.", nameof(publicKey));
        }

        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        int nextOctet = 10;
        await using (var countCmd = conn.CreateCommand())
        {
            countCmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
            countCmd.CommandText = "SELECT COUNT(1) FROM WireGuardPeers";
            nextOctet += Convert.ToInt32(await countCmd.ExecuteScalarAsync(cancellationToken));
        }

        if (nextOctet > 250)
        {
            throw new InvalidOperationException("WireGuard subnet address pool exhausted.");
        }

        var peerId = Guid.NewGuid();
        var ipCidr = $"10.66.0.{nextOctet}/32";

        await using (var insertCmd = conn.CreateCommand())
        {
            insertCmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
            insertCmd.CommandText = """
                INSERT INTO WireGuardPeers (PeerId, DeviceId, PublicKey, AssignedIpCidr, IsRevoked, CreatedAtUtc)
                VALUES (@pid, @did, @pub, @ip, 0, @at)
                """;
            insertCmd.Parameters.AddWithValue("@pid", peerId.ToString("D"));
            insertCmd.Parameters.AddWithValue("@did", deviceId.ToString("D"));
            insertCmd.Parameters.AddWithValue("@pub", publicKey);
            insertCmd.Parameters.AddWithValue("@ip", ipCidr);
            insertCmd.Parameters.AddWithValue("@at", DateTimeOffset.UtcNow.ToString("O"));
            await insertCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        await _audit.LogEventAsync("wireguard.peer_registered", deviceId, peerId.ToString("N"),
            $"Allocated {ipCidr} for device {deviceId}", cancellationToken);

        return new WireGuardPeerDto(peerId, deviceId, publicKey, ipCidr, false);
    }

    public async Task<bool> RevokePeerAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE WireGuardPeers SET IsRevoked = 1 WHERE DeviceId = @did";
        cmd.Parameters.AddWithValue("@did", deviceId.ToString("D"));
        var rows = await cmd.ExecuteNonQueryAsync(cancellationToken);
        if (rows > 0)
        {
            await _audit.LogEventAsync("wireguard.peer_revoked", deviceId, deviceId.ToString("N"),
                $"Revoked WireGuard peer for device {deviceId}", cancellationToken);
        }
        return rows > 0;
    }

    public static string GenerateClientConfigTemplate(WireGuardPeerDto peer, string serverEndpoint, string serverPublicKey)
    {
        return $"""
            [Interface]
            Address = {peer.AssignedIpCidr}
            PrivateKey = <CLIENT_LOCAL_PRIVATE_KEY>

            [Peer]
            PublicKey = {serverPublicKey}
            Endpoint = {serverEndpoint}:51820
            AllowedIPs = 10.66.0.0/24
            PersistentKeepalive = 25
            """;
    }
}
