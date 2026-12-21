using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Contracts;

namespace DroidDesk.Windows.Monitoring;

/// <summary>
/// Real Windows system monitor delegating to <see cref="WindowsTelemetryCollector"/>
/// (reuses Win32 kernel APIs rather than Phase 0 GC-only estimates).
/// </summary>
public sealed class SystemMonitorService : ISystemMonitor
{
    private readonly WindowsTelemetryCollector _collector;

    public SystemMonitorService(WindowsTelemetryCollector? collector = null)
    {
        _collector = collector ?? new WindowsTelemetryCollector();
    }

    public async Task<SystemSummaryDto> GetSystemSummaryAsync(CancellationToken cancellationToken = default)
    {
        var snap = await _collector.CollectAsync(Guid.Empty, "memory", WindowsTelemetryCollector.DefaultMaxProcesses, cancellationToken);
        return new SystemSummaryDto
        {
            CpuUsagePercent = snap.Cpu.OverallPercent ?? 0.0,
            TotalMemoryBytes = snap.Memory.TotalBytes,
            AvailableMemoryBytes = snap.Memory.AvailableBytes,
            Disks = snap.Disks.Select(d => new DiskUsageDto
            {
                VolumeName = d.DriveLetter + "\\",
                TotalBytes = d.TotalBytes,
                FreeBytes = d.FreeBytes
            }).ToList(),
            CapturedAtUtc = snap.CapturedAtUtc
        };
    }

    public async Task<IReadOnlyList<ProcessInfoDto>> GetProcessesAsync(CancellationToken cancellationToken = default)
    {
        var snap = await _collector.CollectAsync(Guid.Empty, "memory", WindowsTelemetryCollector.DefaultMaxProcesses, cancellationToken);
        return snap.Processes.Select(p => new ProcessInfoDto
        {
            ProcessId = p.ProcessId,
            ProcessName = p.ProcessName,
            WorkingSetBytes = p.WorkingSetBytes,
            CpuTimeSeconds = p.CpuPercent
        }).ToList();
    }
}
