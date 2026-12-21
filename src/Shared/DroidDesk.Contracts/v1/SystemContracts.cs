using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Supported power operations on a Windows agent.
/// </summary>
public enum PowerOperation
{
    Lock = 1,
    Sleep = 2,
    Restart = 3,
    Shutdown = 4
}

/// <summary>
/// Summary of system resource utilization.
/// </summary>
public sealed record SystemSummaryDto
{
    public required double CpuUsagePercent { get; init; }
    public required long TotalMemoryBytes { get; init; }
    public required long AvailableMemoryBytes { get; init; }
    public required IReadOnlyList<DiskUsageDto> Disks { get; init; }
    public required DateTimeOffset CapturedAtUtc { get; init; }
}

/// <summary>
/// Disk volume usage summary.
/// </summary>
public sealed record DiskUsageDto
{
    public required string VolumeName { get; init; }
    public required long TotalBytes { get; init; }
    public required long FreeBytes { get; init; }
}

/// <summary>
/// Summary of a running OS process.
/// </summary>
public sealed record ProcessInfoDto
{
    public required int ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public required long WorkingSetBytes { get; init; }
    public double? CpuTimeSeconds { get; init; }
}

/// <summary>
/// Request to perform a power operation on the target Windows device.
/// </summary>
public sealed record PowerOperationRequest
{
    [Required]
    public required Guid SessionId { get; init; }

    [Required]
    public required PowerOperation Operation { get; init; }

    /// <summary>Optional delay in seconds before executing shutdown/restart.</summary>
    [Range(0, 3600)]
    public int DelaySeconds { get; init; }
}
