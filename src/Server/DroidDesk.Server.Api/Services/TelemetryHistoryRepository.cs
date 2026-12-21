using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;

namespace DroidDesk.Server.Api.Services;

/// <summary>
/// Bounded SQLite time-series storage for Windows telemetry history with
/// configurable retention cleanup and range aggregation (15m, 1h, 24h).
/// </summary>
public sealed class TelemetryHistoryRepository
{
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(24);
    public static readonly TimeSpan MinSampleSpacing = TimeSpan.FromSeconds(3);

    private readonly SqliteDbFactory _dbFactory;
    private readonly TimeSpan _retention;
    private DateTimeOffset _lastCleanupUtc = DateTimeOffset.MinValue;

    public TelemetryHistoryRepository(SqliteDbFactory dbFactory, TimeSpan? retention = null)
    {
        _dbFactory = dbFactory;
        _retention = retention ?? DefaultRetention;
    }

    public async Task RecordSnapshotAsync(TelemetrySnapshotDto snapshot, CancellationToken ct = default)
    {
        if (snapshot.SourceDeviceId == Guid.Empty)
        {
            return;
        }

        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(ct);

        // Throttle excessive writes for the same device.
        await using (var checkCmd = conn.CreateCommand())
        {
            checkCmd.CommandText = "SELECT MAX(CapturedAtUtc) FROM TelemetryHistory WHERE DeviceId = @deviceId";
            checkCmd.Parameters.AddWithValue("@deviceId", snapshot.SourceDeviceId.ToString("D"));
            var lastRaw = (await checkCmd.ExecuteScalarAsync(ct))?.ToString();
            if (DateTimeOffset.TryParse(lastRaw, out var lastUtc) &&
                snapshot.CapturedAtUtc - lastUtc < MinSampleSpacing)
            {
                return;
            }
        }

        var primaryDiskPct = snapshot.Disks.Count > 0 ? snapshot.Disks[0].UsagePercent : 0.0;
        var cpuPct = snapshot.Cpu.OverallPercent ?? 0.0;
        var dl = snapshot.Network.DownloadBytesPerSec ?? 0.0;
        var ul = snapshot.Network.UploadBytesPerSec ?? 0.0;

        await using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = """
            INSERT INTO TelemetryHistory (DeviceId, CapturedAtUtc, CpuPercent, MemoryPercent, DiskPercent, DownloadBytesPerSec, UploadBytesPerSec)
            VALUES (@deviceId, @capturedAt, @cpu, @mem, @disk, @dl, @ul)
            """;
        insertCmd.Parameters.AddWithValue("@deviceId", snapshot.SourceDeviceId.ToString("D"));
        insertCmd.Parameters.AddWithValue("@capturedAt", snapshot.CapturedAtUtc.ToString("O"));
        insertCmd.Parameters.AddWithValue("@cpu", cpuPct);
        insertCmd.Parameters.AddWithValue("@mem", snapshot.Memory.UsagePercent);
        insertCmd.Parameters.AddWithValue("@disk", primaryDiskPct);
        insertCmd.Parameters.AddWithValue("@dl", dl);
        insertCmd.Parameters.AddWithValue("@ul", ul);
        await insertCmd.ExecuteNonQueryAsync(ct);

        if (DateTimeOffset.UtcNow - _lastCleanupUtc > TimeSpan.FromMinutes(5))
        {
            _lastCleanupUtc = DateTimeOffset.UtcNow;
            await PruneExpiredAsync(ct);
        }
    }

    public async Task<int> PruneExpiredAsync(CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow - _retention;
        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM TelemetryHistory WHERE CapturedAtUtc < @cutoff";
        cmd.Parameters.AddWithValue("@cutoff", cutoff.ToString("O"));
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<TelemetryHistoryResponseDto> GetHistoryAsync(
        Guid deviceId,
        string range,
        CancellationToken ct = default)
    {
        var normalizedRange = (range ?? "15m").Trim().ToLowerInvariant() switch
        {
            "1h" => "1h",
            "24h" => "24h",
            _ => "15m"
        };

        var window = normalizedRange switch
        {
            "1h" => TimeSpan.FromHours(1),
            "24h" => TimeSpan.FromHours(24),
            _ => TimeSpan.FromMinutes(15)
        };

        var bucketSeconds = normalizedRange switch
        {
            "1h" => 60,
            "24h" => 900,
            _ => 15
        };

        var since = DateTimeOffset.UtcNow - window;
        var raw = new List<(DateTimeOffset At, double Cpu, double Mem, double Disk, double Dl, double Ul)>();

        await using var conn = _dbFactory.CreateConnection();
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT CapturedAtUtc, CpuPercent, MemoryPercent, DiskPercent, DownloadBytesPerSec, UploadBytesPerSec
            FROM TelemetryHistory
            WHERE DeviceId = @deviceId AND CapturedAtUtc >= @since
            ORDER BY CapturedAtUtc ASC
            LIMIT 2000
            """;
        cmd.Parameters.AddWithValue("@deviceId", deviceId.ToString("D"));
        cmd.Parameters.AddWithValue("@since", since.ToString("O"));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (DateTimeOffset.TryParse(reader.GetString(0), out var at))
            {
                raw.Add((at, reader.GetDouble(1), reader.GetDouble(2), reader.GetDouble(3), reader.GetDouble(4), reader.GetDouble(5)));
            }
        }

        var points = raw
            .GroupBy(r =>
            {
                var epoch = r.At.ToUnixTimeSeconds();
                return DateTimeOffset.FromUnixTimeSeconds((epoch / bucketSeconds) * bucketSeconds);
            })
            .OrderBy(g => g.Key)
            .Select(g => new TelemetryHistoryPointDto
            {
                BucketUtc = g.Key,
                AvgCpuPercent = Math.Round(g.Average(x => x.Cpu), 1),
                MaxCpuPercent = Math.Round(g.Max(x => x.Cpu), 1),
                AvgMemoryPercent = Math.Round(g.Average(x => x.Mem), 1),
                AvgDiskPercent = Math.Round(g.Average(x => x.Disk), 1),
                AvgDownloadBytesPerSec = Math.Round(g.Average(x => x.Dl), 1),
                AvgUploadBytesPerSec = Math.Round(g.Average(x => x.Ul), 1)
            })
            .ToList();

        return new TelemetryHistoryResponseDto
        {
            DeviceId = deviceId,
            Range = normalizedRange,
            Points = points
        };
    }
}
