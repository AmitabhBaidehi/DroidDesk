namespace DroidDesk.Contracts.v1;

/// <summary>
/// Full, bounded telemetry snapshot collected on a paired Windows PC via SessionAgent.
/// Missing values are represented as null rather than fabricated zeros.
/// </summary>
public sealed record TelemetrySnapshotDto
{
    public required Guid SourceDeviceId { get; init; }
    public required DateTimeOffset CapturedAtUtc { get; init; }
    public bool IsStale { get; init; }
    public required CpuTelemetryDto Cpu { get; init; }
    public required MemoryTelemetryDto Memory { get; init; }
    public required IReadOnlyList<DiskTelemetryDto> Disks { get; init; }
    public required NetworkTelemetryDto Network { get; init; }
    public required IReadOnlyList<ProcessTelemetryDto> Processes { get; init; }
    public required SystemInfoTelemetryDto System { get; init; }
}

public sealed record CoreCpuTelemetryDto
{
    public required int CoreIndex { get; init; }
    public double? UsagePercent { get; init; }
}

public sealed record CpuTelemetryDto
{
    public double? OverallPercent { get; init; }
    public required string ProcessorName { get; init; }
    public required int LogicalCores { get; init; }
    public int? CurrentMhz { get; init; }
    public IReadOnlyList<CoreCpuTelemetryDto>? PerCore { get; init; }
}

public sealed record MemoryTelemetryDto
{
    public required long TotalBytes { get; init; }
    public required long UsedBytes { get; init; }
    public required long AvailableBytes { get; init; }
    public required double UsagePercent { get; init; }
    public required string PressureLevel { get; init; }
    public long? PagefileTotalBytes { get; init; }
    public long? PagefileUsedBytes { get; init; }
}

public sealed record DiskTelemetryDto
{
    public required string DriveLetter { get; init; }
    public required string VolumeLabel { get; init; }
    public required string FileSystem { get; init; }
    public required long TotalBytes { get; init; }
    public required long UsedBytes { get; init; }
    public required long FreeBytes { get; init; }
    public required double UsagePercent { get; init; }
    public double? ReadBytesPerSec { get; init; }
    public double? WriteBytesPerSec { get; init; }
    public double? ReadOpsPerSec { get; init; }
    public double? WriteOpsPerSec { get; init; }
}

public sealed record NetworkTelemetryDto
{
    public required bool IsConnected { get; init; }
    public double? DownloadBytesPerSec { get; init; }
    public double? UploadBytesPerSec { get; init; }
    public required long TotalReceivedBytes { get; init; }
    public required long TotalSentBytes { get; init; }
    public required IReadOnlyList<NetworkAdapterTelemetryDto> Adapters { get; init; }
}

public sealed record NetworkAdapterTelemetryDto
{
    public required string Name { get; init; }
    public required string Status { get; init; }
    public required IReadOnlyList<string> IPv4Addresses { get; init; }
    public required IReadOnlyList<string> IPv6Addresses { get; init; }
    public required long ReceivedBytes { get; init; }
    public required long SentBytes { get; init; }
    public long? LinkSpeedMbps { get; init; }
}

public sealed record ProcessTelemetryDto
{
    public required int ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public double? CpuPercent { get; init; }
    public required long WorkingSetBytes { get; init; }
    public DateTimeOffset? StartTimeUtc { get; init; }
}

public sealed record SystemInfoTelemetryDto
{
    public required string ComputerName { get; init; }
    public required string WindowsVersion { get; init; }
    public required string WindowsBuild { get; init; }
    public required string ProcessorName { get; init; }
    public required long InstalledMemoryBytes { get; init; }
    public required long UptimeSeconds { get; init; }
    public DateTimeOffset? LastBootTimeUtc { get; init; }
    public required string AgentVersion { get; init; }
    public required string AgentHealth { get; init; }
}

public sealed record TelemetryHistoryPointDto
{
    public required DateTimeOffset BucketUtc { get; init; }
    public required double AvgCpuPercent { get; init; }
    public required double MaxCpuPercent { get; init; }
    public required double AvgMemoryPercent { get; init; }
    public required double AvgDiskPercent { get; init; }
    public required double AvgDownloadBytesPerSec { get; init; }
    public required double AvgUploadBytesPerSec { get; init; }
}

public sealed record TelemetryHistoryResponseDto
{
    public required Guid DeviceId { get; init; }
    public required string Range { get; init; }
    public required IReadOnlyList<TelemetryHistoryPointDto> Points { get; init; }
}

public sealed record TelemetryRelayRequestDto
{
    public required string CorrelationId { get; init; }
    public required Guid CallerDeviceId { get; init; }
    public required Guid TargetDeviceId { get; init; }
    public string ProcessSort { get; init; } = "memory";
    public int MaxProcesses { get; init; } = 20;
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}

public sealed record TelemetryRelayResponseDto
{
    public required string CorrelationId { get; init; }
    public required Guid ResponderDeviceId { get; init; }
    public required bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public TelemetrySnapshotDto? Snapshot { get; init; }
}
