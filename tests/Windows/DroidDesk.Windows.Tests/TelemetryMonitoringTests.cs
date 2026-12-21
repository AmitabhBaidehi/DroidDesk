using DroidDesk.Contracts.v1;
using DroidDesk.Server.Signaling;
using DroidDesk.Windows.Monitoring;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class TelemetryMonitoringTests
{
    private readonly Guid _androidA = Guid.NewGuid();
    private readonly Guid _winA = Guid.NewGuid();
    private readonly Guid _winB = Guid.NewGuid();

    [Fact]
    public async Task WindowsTelemetryCollector_CollectsRealBoundedMetrics_AndHandlesConcurrentCalls()
    {
        var collector = new WindowsTelemetryCollector(TimeSpan.FromMilliseconds(500));
        var tasks = Enumerable.Range(0, 3)
            .Select(_ => collector.CollectAsync(_winA, "memory", 10))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        var snap = results[0];
        Assert.Equal(_winA, snap.SourceDeviceId);
        Assert.True(snap.Memory.TotalBytes > 0);
        Assert.InRange(snap.Memory.UsagePercent, 0.0, 100.0);
        Assert.NotEmpty(snap.Disks);
        Assert.All(snap.Disks, d => Assert.True(d.TotalBytes > 0));
        Assert.InRange(snap.Processes.Count, 1, 10);
        Assert.False(string.IsNullOrWhiteSpace(snap.System.ComputerName));
        Assert.True(snap.System.UptimeSeconds >= 0);

        if (OperatingSystem.IsWindows())
        {
            Assert.NotNull(snap.Cpu.OverallPercent);
            Assert.InRange(snap.Cpu.OverallPercent!.Value, 0.0, 100.0);
        }
    }

    [Fact]
    public void ComputeCounterRate_HandlesCounterResets_AndShortIntervals()
    {
        Assert.Equal(500.0, WindowsTelemetryCollector.ComputeCounterRateBytesPerSec(1000, 2000, 2.0));
        // Counter reset must never emit negative throughput.
        Assert.Equal(0.0, WindowsTelemetryCollector.ComputeCounterRateBytesPerSec(5000, 200, 2.0));
        // Too-short interval returns null rather than divide-by-zero spike.
        Assert.Null(WindowsTelemetryCollector.ComputeCounterRateBytesPerSec(1000, 2000, 0.01));
    }

    [Fact]
    public async Task AgentTelemetryRelayHandler_EnforcesTargetIsolation_Expiry_AndReplay()
    {
        var collector = new WindowsTelemetryCollector();
        var handler = new AgentTelemetryRelayHandler(_winA, collector);

        var mismatch = await handler.HandleRequestAsync(new TelemetryRelayRequestDto
        {
            CorrelationId = "t-mismatch",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winB,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        });
        Assert.False(mismatch.Success);
        Assert.Equal("TARGET_MISMATCH", mismatch.ErrorCode);

        var expired = await handler.HandleRequestAsync(new TelemetryRelayRequestDto
        {
            CorrelationId = "t-exp",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1)
        });
        Assert.False(expired.Success);
        Assert.Equal("REQUEST_EXPIRED", expired.ErrorCode);

        var okReq = new TelemetryRelayRequestDto
        {
            CorrelationId = "t-ok",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        };
        var ok = await handler.HandleRequestAsync(okReq);
        Assert.True(ok.Success);
        Assert.NotNull(ok.Snapshot);

        var replay = await handler.HandleRequestAsync(okReq);
        Assert.False(replay.Success);
        Assert.Equal("REPLAY_REJECTED", replay.ErrorCode);
    }

    [Fact]
    public async Task AgentTelemetryRelayService_ReturnsOfflineWithoutFallback_AndRejectsSpoofedResponder()
    {
        var files = new AgentFileRelayService();
        var telRelay = new AgentTelemetryRelayService(files);

        var offline = await telRelay.RequestTelemetryAsync(new TelemetryRelayRequestDto
        {
            CorrelationId = "tr-off",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        }, (_, _) => Task.CompletedTask);
        Assert.False(offline.Success);
        Assert.Equal("AGENT_OFFLINE", offline.ErrorCode);

        files.RegisterAgentConnection(_winA, "conn-a");
        var resp = await telRelay.RequestTelemetryAsync(new TelemetryRelayRequestDto
        {
            CorrelationId = "tr-spoof",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        }, (_, r) =>
        {
            Assert.False(telRelay.CompleteTelemetry(_winB, new TelemetryRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true
            }));
            Assert.True(telRelay.CompleteTelemetry(_winA, new TelemetryRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true
            }));
            return Task.CompletedTask;
        });
        Assert.True(resp.Success);
    }

    [Fact]
    public void PerCoreCpu_And_DiskOpsRate_HandleDeltas_Resets_AndMissingIntervals()
    {
        // Normal delta: kernel includes idle, so idle=600, kernel=800, user=200 => total=1000, busy=400 => 40%
        var corePct = WindowsTelemetryCollector.ComputeCoreUsagePercent(
            prevIdle: 0, prevKernel: 0, prevUser: 0,
            currIdle: 600, currKernel: 800, currUser: 200);
        Assert.Equal(40.0, corePct);

        // Counter reset returns null (never fabricated zero).
        Assert.Null(WindowsTelemetryCollector.ComputeCoreUsagePercent(
            prevIdle: 500, prevKernel: 800, prevUser: 200,
            currIdle: 100, currKernel: 200, currUser: 50));

        // Zero total delta returns null.
        Assert.Null(WindowsTelemetryCollector.ComputeCoreUsagePercent(100, 200, 300, 100, 200, 300));

        // Disk IOPS rate normal delta, reset, and short interval.
        Assert.Equal(50.0, WindowsTelemetryCollector.ComputeOpsRatePerSec(100, 200, 2.0));
        Assert.Null(WindowsTelemetryCollector.ComputeOpsRatePerSec(200, 50, 2.0));
        Assert.Null(WindowsTelemetryCollector.ComputeOpsRatePerSec(10, 20, 0.01));
    }

    [Fact]
    public async Task WindowsTelemetryCollector_SecondSamplePopulatesPerCoreCpu()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var collector = new WindowsTelemetryCollector(TimeSpan.FromMilliseconds(50));
        var first = await collector.CollectAsync(_winA, "memory", 10);
        await Task.Delay(120);
        var second = await collector.CollectAsync(_winA, "memory", 10);

        Assert.NotNull(second.Cpu.PerCore);
        Assert.Equal(Environment.ProcessorCount, second.Cpu.PerCore!.Count);
        Assert.All(second.Cpu.PerCore, c =>
        {
            if (c.UsagePercent.HasValue)
            {
                Assert.InRange(c.UsagePercent.Value, 0.0, 100.0);
            }
        });
        // Ensure disk capacity is preserved even when I/O counters are warming up.
        Assert.NotEmpty(first.Disks);
        Assert.NotEmpty(second.Disks);
    }

    [Fact]
    public void PdhDiskIoMonitor_CollectsNonElevatedLogicalDiskCounters_AndDisposesCleanly()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var monitor = new PdhDiskIoMonitor();
        // First sample primes baseline (may be null).
        _ = monitor.Sample();
        Assert.True(monitor.IsInitialized);

        Thread.Sleep(250);
        var sample = monitor.Sample();
        Assert.NotNull(sample);
        Assert.NotEmpty(sample!);
        Assert.DoesNotContain("_Total", sample!.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(sample.Keys, k => k.Equals("C:", StringComparison.OrdinalIgnoreCase));
        Assert.All(sample.Values, v =>
        {
            if (v.ReadBytesPerSec.HasValue) Assert.True(v.ReadBytesPerSec.Value >= 0.0);
            if (v.WriteBytesPerSec.HasValue) Assert.True(v.WriteBytesPerSec.Value >= 0.0);
            if (v.ReadOpsPerSec.HasValue) Assert.True(v.ReadOpsPerSec.Value >= 0.0);
            if (v.WriteOpsPerSec.HasValue) Assert.True(v.WriteOpsPerSec.Value >= 0.0);
        });
    }
}
