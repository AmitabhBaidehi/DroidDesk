using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using DroidDesk.Contracts.v1;
using Microsoft.Win32;

namespace DroidDesk.Windows.Monitoring;

/// <summary>
/// Collects accurate, bounded Windows system telemetry directly on the target PC
/// using Win32 kernel APIs (GetSystemTimes, GlobalMemoryStatusEx), DriveInfo,
/// NetworkInterface counter deltas, and safe Process enumeration.
/// Never exposes process command-line arguments and never fabricates zero on missing data.
/// </summary>
public sealed class WindowsTelemetryCollector : IDisposable
{
    public const int DefaultMaxProcesses = 20;
    public const int MaxAllowedProcesses = 50;
    public const string DefaultAgentVersion = "0.1.0";

    private readonly object _lock = new();
    private readonly SemaphoreSlim _collectGate = new(1, 1);
    private readonly TimeSpan _minCacheInterval;
    private readonly string _processorName;
    private readonly int? _processorMhz;

    private TelemetrySnapshotDto? _cachedSnapshot;
    private DateTimeOffset _cachedAtUtc = DateTimeOffset.MinValue;
    private string _cachedSort = "memory";

    // CPU baseline (GetSystemTimes)
    private bool _hasCpuBaseline;
    private ulong _lastIdle;
    private ulong _lastKernel;
    private ulong _lastUser;

    // Per-core CPU baseline (NtQuerySystemInformation)
    private (long Idle, long Kernel, long User)[]? _lastPerCore;

    // Non-elevated PDH disk I/O monitor (LogicalDisk English counters)
    private readonly PdhDiskIoMonitor _pdhDiskIo = new();

    // Network baseline
    private bool _hasNetBaseline;
    private DateTimeOffset _lastNetSampleUtc;
    private long _lastNetRx;
    private long _lastNetTx;
    private string _lastAdapterSignature = string.Empty;

    // Per-process CPU baselines
    private Dictionary<int, (TimeSpan CpuTime, DateTimeOffset SampleUtc)> _lastProcCpu = new();

    public WindowsTelemetryCollector(TimeSpan? minCacheInterval = null)
    {
        _minCacheInterval = minCacheInterval ?? TimeSpan.FromMilliseconds(900);
        (_processorName, _processorMhz) = ReadProcessorInfo();
    }

    public async Task<TelemetrySnapshotDto> CollectAsync(
        Guid sourceDeviceId,
        string processSort = "memory",
        int maxProcesses = DefaultMaxProcesses,
        CancellationToken cancellationToken = default)
    {
        var sort = string.Equals(processSort, "cpu", StringComparison.OrdinalIgnoreCase) ? "cpu" : "memory";
        var limit = Math.Clamp(maxProcesses, 1, MaxAllowedProcesses);

        await _collectGate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (_cachedSnapshot is not null &&
                _cachedSnapshot.SourceDeviceId == sourceDeviceId &&
                _cachedSort == sort &&
                now - _cachedAtUtc < _minCacheInterval)
            {
                return _cachedSnapshot;
            }

            // Ensure a CPU baseline exists before returning so first real sample is meaningful.
            if (OperatingSystem.IsWindows() && !_hasCpuBaseline)
            {
                TrySampleCpuPercent();
                TrySamplePerCoreCpu();
                await Task.Delay(150, cancellationToken);
            }

            var cpuPercent = OperatingSystem.IsWindows() ? TrySampleCpuPercent() : null;
            var perCore = OperatingSystem.IsWindows() ? TrySamplePerCoreCpu() : null;
            var memory = CollectMemory();
            var disks = CollectDisks(now);
            var network = CollectNetwork(now);
            var processes = CollectProcesses(now, sort, limit);
            var uptimeSec = Environment.TickCount64 / 1000L;
            var bootTimeUtc = now.AddSeconds(-uptimeSec);

            var snapshot = new TelemetrySnapshotDto
            {
                SourceDeviceId = sourceDeviceId,
                CapturedAtUtc = now,
                IsStale = false,
                Cpu = new CpuTelemetryDto
                {
                    OverallPercent = cpuPercent,
                    ProcessorName = _processorName,
                    LogicalCores = Environment.ProcessorCount,
                    CurrentMhz = _processorMhz,
                    PerCore = perCore
                },
                Memory = memory,
                Disks = disks,
                Network = network,
                Processes = processes,
                System = new SystemInfoTelemetryDto
                {
                    ComputerName = Environment.MachineName,
                    WindowsVersion = RuntimeInformation.OSDescription,
                    WindowsBuild = Environment.OSVersion.Version.ToString(),
                    ProcessorName = _processorName,
                    InstalledMemoryBytes = memory.TotalBytes,
                    UptimeSeconds = uptimeSec,
                    LastBootTimeUtc = bootTimeUtc,
                    AgentVersion = DefaultAgentVersion,
                    AgentHealth = "Healthy"
                }
            };

            _cachedSnapshot = snapshot;
            _cachedAtUtc = now;
            _cachedSort = sort;
            return snapshot;
        }
        finally
        {
            _collectGate.Release();
        }
    }

    public static double? ComputeCounterRateBytesPerSec(
        long previousTotal,
        long currentTotal,
        double elapsedSeconds)
    {
        if (elapsedSeconds <= 0.05)
        {
            return null;
        }

        // Handle counter resets safely (never emit negative throughput).
        if (currentTotal < previousTotal)
        {
            return 0.0;
        }

        return Math.Round((currentTotal - previousTotal) / elapsedSeconds, 1);
    }

    private double? TrySampleCpuPercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return null;
        }

        var idle = ToUInt64(idleFt);
        var kernel = ToUInt64(kernelFt);
        var user = ToUInt64(userFt);

        lock (_lock)
        {
            if (!_hasCpuBaseline)
            {
                _lastIdle = idle;
                _lastKernel = kernel;
                _lastUser = user;
                _hasCpuBaseline = true;
                return null;
            }

            if (idle < _lastIdle || kernel < _lastKernel || user < _lastUser)
            {
                _lastIdle = idle;
                _lastKernel = kernel;
                _lastUser = user;
                return null;
            }

            var idleDelta = idle - _lastIdle;
            var totalDelta = (kernel - _lastKernel) + (user - _lastUser);

            _lastIdle = idle;
            _lastKernel = kernel;
            _lastUser = user;

            if (totalDelta == 0)
            {
                return 0.0;
            }

            var busy = totalDelta >= idleDelta ? totalDelta - idleDelta : 0;
            return Math.Round(Math.Clamp((busy * 100.0) / totalDelta, 0.0, 100.0), 1);
        }
    }

    private static MemoryTelemetryDto CollectMemory()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref status) && status.ullTotalPhys > 0)
            {
                var total = (long)status.ullTotalPhys;
                var avail = (long)status.ullAvailPhys;
                var used = Math.Max(0L, total - avail);
                var pct = Math.Round(Math.Clamp((used * 100.0) / total, 0.0, 100.0), 1);
                var pfTotal = status.ullTotalPageFile > 0 ? (long?)status.ullTotalPageFile : null;
                var pfUsed = status.ullTotalPageFile >= status.ullAvailPageFile && status.ullTotalPageFile > 0
                    ? (long?)(status.ullTotalPageFile - status.ullAvailPageFile)
                    : null;

                return new MemoryTelemetryDto
                {
                    TotalBytes = total,
                    UsedBytes = used,
                    AvailableBytes = avail,
                    UsagePercent = pct,
                    PressureLevel = pct >= 85.0 ? "High" : pct >= 70.0 ? "Elevated" : "Normal",
                    PagefileTotalBytes = pfTotal,
                    PagefileUsedBytes = pfUsed
                };
            }
        }

        // Cross-platform fallback for non-Windows test hosts only.
        var gcInfo = GC.GetGCMemoryInfo();
        var totalFb = Math.Max(1L, gcInfo.TotalAvailableMemoryBytes);
        var usedFb = Math.Clamp(GC.GetTotalMemory(false), 0L, totalFb);
        var availFb = Math.Max(0L, totalFb - usedFb);
        var pctFb = Math.Round((usedFb * 100.0) / totalFb, 1);
        return new MemoryTelemetryDto
        {
            TotalBytes = totalFb,
            UsedBytes = usedFb,
            AvailableBytes = availFb,
            UsagePercent = pctFb,
            PressureLevel = pctFb >= 85.0 ? "High" : pctFb >= 70.0 ? "Elevated" : "Normal"
        };
    }

    public static double? ComputeOpsRatePerSec(
        uint previousCount,
        uint currentCount,
        double elapsedSeconds)
    {
        if (elapsedSeconds <= 0.05)
        {
            return null;
        }

        if (currentCount < previousCount)
        {
            return null;
        }

        return Math.Round((currentCount - previousCount) / elapsedSeconds, 1);
    }

    public static double? ComputeCoreUsagePercent(
        long prevIdle, long prevKernel, long prevUser,
        long currIdle, long currKernel, long currUser)
    {
        if (currIdle < prevIdle || currKernel < prevKernel || currUser < prevUser)
        {
            return null;
        }

        var idleDelta = currIdle - prevIdle;
        var kernelDelta = currKernel - prevKernel;
        var userDelta = currUser - prevUser;
        var totalDelta = kernelDelta + userDelta;
        if (totalDelta <= 0)
        {
            return null;
        }

        // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION.KernelTime includes IdleTime.
        var busy = totalDelta >= idleDelta ? totalDelta - idleDelta : 0;
        return Math.Round(Math.Clamp((busy * 100.0) / totalDelta, 0.0, 100.0), 1);
    }

    private IReadOnlyList<CoreCpuTelemetryDto>? TrySamplePerCoreCpu()
    {
        var coreCount = Math.Max(1, Environment.ProcessorCount);
        var structSize = Marshal.SizeOf<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>();
        var bufferSize = structSize * coreCount;
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var status = NtQuerySystemInformation(
                SystemProcessorPerformanceInformation,
                buffer,
                (uint)bufferSize,
                out var returnLength);
            if (status != 0 || returnLength < structSize)
            {
                return null;
            }

            var actualCores = Math.Min(coreCount, (int)(returnLength / structSize));
            var current = new (long Idle, long Kernel, long User)[actualCores];
            for (var i = 0; i < actualCores; i++)
            {
                var info = Marshal.PtrToStructure<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>(buffer + (i * structSize));
                current[i] = (info.IdleTime, info.KernelTime, info.UserTime);
            }

            lock (_lock)
            {
                if (_lastPerCore is null || _lastPerCore.Length != actualCores)
                {
                    _lastPerCore = current;
                    return null;
                }

                var list = new List<CoreCpuTelemetryDto>(actualCores);
                for (var i = 0; i < actualCores; i++)
                {
                    var prev = _lastPerCore[i];
                    var curr = current[i];
                    list.Add(new CoreCpuTelemetryDto
                    {
                        CoreIndex = i,
                        UsagePercent = ComputeCoreUsagePercent(prev.Idle, prev.Kernel, prev.User, curr.Idle, curr.Kernel, curr.User)
                    });
                }

                _lastPerCore = current;
                return list;
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private IReadOnlyList<DiskTelemetryDto> CollectDisks(DateTimeOffset now)
    {
        var ioMap = OperatingSystem.IsWindows() ? _pdhDiskIo.Sample() : null;
        var list = new List<DiskTelemetryDto>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady || drive.TotalSize <= 0)
                {
                    continue;
                }

                var driveLetter = drive.Name.TrimEnd('\\');
                var total = drive.TotalSize;
                var free = drive.AvailableFreeSpace;
                var used = Math.Max(0L, total - free);

                DiskIoSample io = default;
                var hasIo = ioMap is not null && ioMap.TryGetValue(driveLetter, out io);

                list.Add(new DiskTelemetryDto
                {
                    DriveLetter = driveLetter,
                    VolumeLabel = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel,
                    FileSystem = drive.DriveFormat,
                    TotalBytes = total,
                    UsedBytes = used,
                    FreeBytes = free,
                    UsagePercent = Math.Round(Math.Clamp((used * 100.0) / total, 0.0, 100.0), 1),
                    ReadBytesPerSec = hasIo ? io.ReadBytesPerSec : null,
                    WriteBytesPerSec = hasIo ? io.WriteBytesPerSec : null,
                    ReadOpsPerSec = hasIo ? io.ReadOpsPerSec : null,
                    WriteOpsPerSec = hasIo ? io.WriteOpsPerSec : null
                });
            }
            catch
            {
                // Skip transient or inaccessible volumes safely.
            }
        }
        return list;
    }

    private NetworkTelemetryDto CollectNetwork(DateTimeOffset now)
    {
        var adapters = new List<NetworkAdapterTelemetryDto>();
        long totalRx = 0;
        long totalTx = 0;
        var isConnected = false;

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }
                if (ni.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                var stats = ni.GetIPv4Statistics();
                var props = ni.GetIPProperties();
                var ipv4 = props.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString())
                    .ToList();
                var ipv6 = props.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)
                    .Select(a => a.Address.ToString())
                    .ToList();

                totalRx += stats.BytesReceived;
                totalTx += stats.BytesSent;
                if (ipv4.Count > 0 || ipv6.Count > 0)
                {
                    isConnected = true;
                }

                adapters.Add(new NetworkAdapterTelemetryDto
                {
                    Name = ni.Name,
                    Status = ni.OperationalStatus.ToString(),
                    IPv4Addresses = ipv4,
                    IPv6Addresses = ipv6,
                    ReceivedBytes = stats.BytesReceived,
                    SentBytes = stats.BytesSent,
                    LinkSpeedMbps = ni.Speed > 0 ? ni.Speed / 1_000_000L : null
                });
            }
        }
        catch
        {
            // Keep partial results safely.
        }

        var signature = string.Join('|', adapters.Select(a => a.Name).OrderBy(n => n, StringComparer.Ordinal));
        double? dlRate = null;
        double? ulRate = null;

        lock (_lock)
        {
            if (_hasNetBaseline && string.Equals(_lastAdapterSignature, signature, StringComparison.Ordinal))
            {
                var elapsed = (now - _lastNetSampleUtc).TotalSeconds;
                dlRate = ComputeCounterRateBytesPerSec(_lastNetRx, totalRx, elapsed);
                ulRate = ComputeCounterRateBytesPerSec(_lastNetTx, totalTx, elapsed);
            }

            _lastNetRx = totalRx;
            _lastNetTx = totalTx;
            _lastNetSampleUtc = now;
            _lastAdapterSignature = signature;
            _hasNetBaseline = true;
        }

        return new NetworkTelemetryDto
        {
            IsConnected = isConnected,
            DownloadBytesPerSec = dlRate,
            UploadBytesPerSec = ulRate,
            TotalReceivedBytes = totalRx,
            TotalSentBytes = totalTx,
            Adapters = adapters.Take(8).ToList()
        };
    }

    private IReadOnlyList<ProcessTelemetryDto> CollectProcesses(DateTimeOffset now, string sort, int limit)
    {
        var nextBaseline = new Dictionary<int, (TimeSpan CpuTime, DateTimeOffset SampleUtc)>();
        var items = new List<ProcessTelemetryDto>();
        var coreCount = Math.Max(1, Environment.ProcessorCount);

        foreach (var proc in Process.GetProcesses())
        {
            using (proc)
            {
                try
                {
                    var pid = proc.Id;
                    var name = proc.ProcessName;
                    var ws = proc.WorkingSet64;
                    double? cpuPct = null;

                    try
                    {
                        var cpuTime = proc.TotalProcessorTime;
                        nextBaseline[pid] = (cpuTime, now);
                        if (_lastProcCpu.TryGetValue(pid, out var prev))
                        {
                            var elapsedMs = (now - prev.SampleUtc).TotalMilliseconds;
                            if (elapsedMs > 100 && cpuTime >= prev.CpuTime)
                            {
                                var usedMs = (cpuTime - prev.CpuTime).TotalMilliseconds;
                                cpuPct = Math.Round(Math.Clamp((usedMs / (elapsedMs * coreCount)) * 100.0, 0.0, 100.0), 1);
                            }
                        }
                    }
                    catch
                    {
                        // Protected system processes may deny TotalProcessorTime.
                    }

                    DateTimeOffset? startUtc = null;
                    try
                    {
                        startUtc = proc.StartTime.ToUniversalTime();
                    }
                    catch
                    {
                        // Access denied on protected processes.
                    }

                    items.Add(new ProcessTelemetryDto
                    {
                        ProcessId = pid,
                        ProcessName = name,
                        CpuPercent = cpuPct,
                        WorkingSetBytes = ws,
                        StartTimeUtc = startUtc
                    });
                }
                catch
                {
                    // Process exited or access denied during enumeration.
                }
            }
        }

        lock (_lock)
        {
            _lastProcCpu = nextBaseline;
        }

        var ordered = sort == "cpu"
            ? items.OrderByDescending(p => p.CpuPercent ?? -1).ThenByDescending(p => p.WorkingSetBytes)
            : items.OrderByDescending(p => p.WorkingSetBytes);

        return ordered.Take(limit).ToList();
    }

    private static (string Name, int? Mhz) ReadProcessorInfo()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                var name = key?.GetValue("ProcessorNameString")?.ToString()?.Trim();
                var mhzObj = key?.GetValue("~MHz");
                int? mhz = mhzObj is int i ? i : null;
                return (string.IsNullOrWhiteSpace(name) ? "Windows Processor" : name, mhz);
            }
            catch
            {
                // Ignore registry access failures.
            }
        }
        return ($"{RuntimeInformation.ProcessArchitecture} Processor", null);
    }

    private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    public void Dispose()
    {
        _pdhDiskIo.Dispose();
    }

    private const int SystemProcessorPerformanceInformation = 8;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private const uint IoctlDiskPerformance = 0x00070020;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION
    {
        public long IdleTime;
        public long KernelTime;
        public long UserTime;
        public long DpcTime;
        public long InterruptTime;
        public uint InterruptCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISK_PERFORMANCE
    {
        public long BytesRead;
        public long BytesWritten;
        public long ReadTime;
        public long WriteTime;
        public long IdleTime;
        public uint ReadCount;
        public uint WriteCount;
        public uint QueueDepth;
        public uint SplitCount;
        public long QueryTime;
        public uint StorageDeviceNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)]
        public string StorageManagerName;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(
        int systemInformationClass,
        IntPtr systemInformation,
        uint systemInformationLength,
        out uint returnLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
