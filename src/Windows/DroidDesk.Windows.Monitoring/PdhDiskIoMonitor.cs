using System.Runtime.InteropServices;

namespace DroidDesk.Windows.Monitoring;

public readonly record struct DiskIoSample(
    double? ReadBytesPerSec,
    double? WriteBytesPerSec,
    double? ReadOpsPerSec,
    double? WriteOpsPerSec);

/// <summary>
/// Non-elevated Windows disk I/O monitor powered by native PDH (pdh.dll)
/// LogicalDisk English counters, mapped directly by drive letter (e.g. "C:", "E:").
/// Excludes "_Total" and "HarddiskVolume*" instances and never fabricates zero on missing data.
/// </summary>
public sealed class PdhDiskIoMonitor : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhCstatusValidData = 0x00000000;
    private const uint PdhCstatusNewData = 0x00000001;

    private readonly object _lock = new();
    private IntPtr _query = IntPtr.Zero;
    private IntPtr _readBytesCounter = IntPtr.Zero;
    private IntPtr _writeBytesCounter = IntPtr.Zero;
    private IntPtr _readsCounter = IntPtr.Zero;
    private IntPtr _writesCounter = IntPtr.Zero;
    private bool _initialized;
    private bool _hasBaseline;
    private bool _disposed;

    public bool IsInitialized => _initialized && !_disposed;

    public Dictionary<string, DiskIoSample>? Sample()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return null;
            }

            if (!_initialized && !TryInitializeLocked())
            {
                return null;
            }

            if (PdhCollectQueryData(_query) != 0)
            {
                return null;
            }

            if (!_hasBaseline)
            {
                _hasBaseline = true;
                return null;
            }

            var readBytes = ReadCounterArray(_readBytesCounter);
            var writeBytes = ReadCounterArray(_writeBytesCounter);
            var reads = ReadCounterArray(_readsCounter);
            var writes = ReadCounterArray(_writesCounter);

            var allKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (readBytes is not null) allKeys.UnionWith(readBytes.Keys);
            if (writeBytes is not null) allKeys.UnionWith(writeBytes.Keys);
            if (reads is not null) allKeys.UnionWith(reads.Keys);
            if (writes is not null) allKeys.UnionWith(writes.Keys);

            if (allKeys.Count == 0)
            {
                return null;
            }

            var result = new Dictionary<string, DiskIoSample>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in allKeys)
            {
                result[key] = new DiskIoSample(
                    ReadBytesPerSec: TryGetRounded(readBytes, key),
                    WriteBytesPerSec: TryGetRounded(writeBytes, key),
                    ReadOpsPerSec: TryGetRounded(reads, key),
                    WriteOpsPerSec: TryGetRounded(writes, key));
            }
            return result;
        }
    }

    private static double? TryGetRounded(Dictionary<string, double>? map, string key)
    {
        if (map is not null && map.TryGetValue(key, out var val) && double.IsFinite(val) && val >= 0.0)
        {
            return Math.Round(val, 1);
        }
        return null;
    }

    private bool TryInitializeLocked()
    {
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0 || _query == IntPtr.Zero)
            {
                return false;
            }

            var ok =
                PdhAddEnglishCounterW(_query, @"\LogicalDisk(*)\Disk Read Bytes/sec", IntPtr.Zero, out _readBytesCounter) == 0 &&
                PdhAddEnglishCounterW(_query, @"\LogicalDisk(*)\Disk Write Bytes/sec", IntPtr.Zero, out _writeBytesCounter) == 0 &&
                PdhAddEnglishCounterW(_query, @"\LogicalDisk(*)\Disk Reads/sec", IntPtr.Zero, out _readsCounter) == 0 &&
                PdhAddEnglishCounterW(_query, @"\LogicalDisk(*)\Disk Writes/sec", IntPtr.Zero, out _writesCounter) == 0;

            if (!ok)
            {
                CloseLocked();
                return false;
            }

            // Prime baseline immediately on init.
            if (PdhCollectQueryData(_query) == 0)
            {
                _hasBaseline = true;
            }

            _initialized = true;
            return true;
        }
        catch
        {
            CloseLocked();
            return false;
        }
    }

    private static Dictionary<string, double>? ReadCounterArray(IntPtr counter)
    {
        if (counter == IntPtr.Zero)
        {
            return null;
        }

        uint bufferSize = 0;
        uint itemCount = 0;
        var status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref itemCount, IntPtr.Zero);
        if (status != PdhMoreData || bufferSize == 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref itemCount, buffer);
            if (status != 0 || itemCount == 0)
            {
                return null;
            }

            var dict = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buffer + (i * itemSize));
                if (item.FmtValue.CStatus != PdhCstatusValidData && item.FmtValue.CStatus != PdhCstatusNewData)
                {
                    continue;
                }

                var name = Marshal.PtrToStringUni(item.SzName)?.Trim();
                if (string.IsNullOrEmpty(name) ||
                    string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("HarddiskVolume", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                dict[name] = item.FmtValue.DoubleValue;
            }
            return dict;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void CloseLocked()
    {
        if (_query != IntPtr.Zero)
        {
            try
            {
                PdhCloseQuery(_query);
            }
            catch
            {
                // Ignore handle cleanup errors.
            }
            _query = IntPtr.Zero;
        }
        _readBytesCounter = IntPtr.Zero;
        _writeBytesCounter = IntPtr.Zero;
        _readsCounter = IntPtr.Zero;
        _writesCounter = IntPtr.Zero;
        _initialized = false;
        _hasBaseline = false;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            CloseLocked();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE
    {
        public uint CStatus;
        public uint Padding;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr SzName;
        public PDH_FMT_COUNTERVALUE FmtValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        IntPtr hCounter,
        uint dwFormat,
        ref uint lpdwBufferSize,
        ref uint lpdwItemCount,
        IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr hQuery);
}
