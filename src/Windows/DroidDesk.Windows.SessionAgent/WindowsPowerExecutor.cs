using System.Diagnostics;
using System.Runtime.InteropServices;
using DroidDesk.Contracts.v1;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Executes allowlisted power operations strictly inside the target Windows SessionAgent.
/// Enforces explicit confirmation for shutdown/restart, countdown bounds (5..3600s),
/// and ownership tracking so cancel_shutdown only aborts operations initiated by DroidDesk.
/// </summary>
public sealed class WindowsPowerExecutor
{
    public const int MinDelaySeconds = 5;
    public const int MaxDelaySeconds = 3600;

    public static readonly HashSet<string> AllowedActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "lock",
        "sleep",
        "restart",
        "shutdown",
        "cancel_shutdown"
    };

    private sealed record PendingScheduledPower(
        Guid OperationId,
        Guid OwnerDeviceId,
        string Action,
        DateTimeOffset ScheduledForUtc);

    private readonly object _lock = new();
    private readonly Func<bool> _lockWorkstation;
    private readonly Func<bool> _requestSleep;
    private readonly Func<string, (int ExitCode, string StdErr)> _runShutdownExe;
    private PendingScheduledPower? _pending;

    public WindowsPowerExecutor(
        Func<bool>? lockWorkstation = null,
        Func<bool>? requestSleep = null,
        Func<string, (int ExitCode, string StdErr)>? runShutdownExe = null)
    {
        _lockWorkstation = lockWorkstation ?? DefaultLockWorkstation;
        _requestSleep = requestSleep ?? DefaultRequestSleep;
        _runShutdownExe = runShutdownExe ?? DefaultRunShutdownExe;
    }

    public PowerRelayResponseDto Execute(Guid localDeviceId, PowerRelayRequestDto request)
    {
        var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedActions.Contains(action))
        {
            return Fail(localDeviceId, request.CorrelationId, "INVALID_POWER_ACTION", $"Unsupported power action '{action}'.");
        }

        return action switch
        {
            "lock" => ExecuteLock(localDeviceId, request),
            "sleep" => ExecuteSleep(localDeviceId, request),
            "restart" => ExecuteScheduled(localDeviceId, request, "restart", "/r"),
            "shutdown" => ExecuteScheduled(localDeviceId, request, "shutdown", "/s"),
            "cancel_shutdown" => ExecuteCancel(localDeviceId, request),
            _ => Fail(localDeviceId, request.CorrelationId, "INVALID_POWER_ACTION", "Unsupported power action.")
        };
    }

    private PowerRelayResponseDto ExecuteLock(Guid localDeviceId, PowerRelayRequestDto request)
    {
        var ok = _lockWorkstation();
        if (!ok)
        {
            return Fail(localDeviceId, request.CorrelationId, "LOCK_FAILED", "Windows could not lock the active interactive session.");
        }

        // Win32 LockWorkStation() returns true when the request is initiated; it does not synchronously confirm desktop lock.
        return Ok(localDeviceId, request, "lock", "ExecutionInitiated", null, null, "Workstation lock initiated via Windows API (screen lock state not synchronously verified).");
    }

    private PowerRelayResponseDto ExecuteSleep(Guid localDeviceId, PowerRelayRequestDto request)
    {
        if (!request.Confirmed)
        {
            return Fail(localDeviceId, request.CorrelationId, "CONFIRMATION_REQUIRED", "Explicit confirmation is required for sleep.");
        }

        var ok = _requestSleep();
        if (!ok)
        {
            return Fail(localDeviceId, request.CorrelationId, "SLEEP_FAILED", "Windows rejected the sleep request (check power policy or hardware support).");
        }

        return Ok(localDeviceId, request, "sleep", "ExecutionInitiated", null, null, "Sleep request submitted to Windows (resume outcome cannot be verified while host sleeps).");
    }

    private PowerRelayResponseDto ExecuteScheduled(Guid localDeviceId, PowerRelayRequestDto request, string action, string flag)
    {
        if (!request.Confirmed)
        {
            return Fail(localDeviceId, request.CorrelationId, "CONFIRMATION_REQUIRED", $"Explicit confirmation is required for {action}.");
        }

        if (request.DelaySeconds < MinDelaySeconds || request.DelaySeconds > MaxDelaySeconds)
        {
            return Fail(localDeviceId, request.CorrelationId, "INVALID_DELAY", $"Countdown must be between {MinDelaySeconds} and {MaxDelaySeconds} seconds.");
        }

        lock (_lock)
        {
            if (_pending is not null && _pending.ScheduledForUtc > DateTimeOffset.UtcNow)
            {
                return Fail(localDeviceId, request.CorrelationId, "ALREADY_SCHEDULED",
                    $"A {_pending.Action} is already scheduled until {_pending.ScheduledForUtc:HH:mm:ss} UTC. Cancel it first.");
            }

            var args = $"{flag} /t {request.DelaySeconds} /c \"DroidDesk remote {action} requested\"";
            var (exitCode, stdErr) = _runShutdownExe(args);
            if (exitCode != 0)
            {
                return Fail(localDeviceId, request.CorrelationId, "SHUTDOWN_CMD_FAILED",
                    string.IsNullOrWhiteSpace(stdErr) ? $"shutdown.exe returned exit code {exitCode}." : stdErr.Trim());
            }

            var scheduledFor = DateTimeOffset.UtcNow.AddSeconds(request.DelaySeconds);
            _pending = new PendingScheduledPower(request.OperationId, request.CallerDeviceId, action, scheduledFor);
            return Ok(localDeviceId, request, action, "Scheduled", request.DelaySeconds, scheduledFor,
                $"Windows {action} scheduled in {request.DelaySeconds}s.");
        }
    }

    private PowerRelayResponseDto ExecuteCancel(Guid localDeviceId, PowerRelayRequestDto request)
    {
        lock (_lock)
        {
            if (_pending is null)
            {
                return Fail(localDeviceId, request.CorrelationId, "NO_PENDING_POWER_OP",
                    "No DroidDesk-initiated shutdown or restart is tracked by this Agent session.");
            }

            if (_pending.ScheduledForUtc <= DateTimeOffset.UtcNow)
            {
                _pending = null;
                return Fail(localDeviceId, request.CorrelationId, "OPERATION_EXPIRED",
                    "Tracked shutdown/restart countdown has already elapsed; refusing to abort any unrelated OS shutdown.");
            }

            if (request.TargetOperationId.HasValue && request.TargetOperationId.Value != _pending.OperationId)
            {
                return Fail(localDeviceId, request.CorrelationId, "OPERATION_MISMATCH",
                    "Requested operation ID does not match the active DroidDesk-scheduled operation.");
            }

            if (_pending.OwnerDeviceId != request.CallerDeviceId)
            {
                return Fail(localDeviceId, request.CorrelationId, "POWER_UNAUTHORIZED",
                    "Only the paired device that scheduled this operation may cancel it.");
            }

            // Note: Windows shutdown.exe /a does not accept an operation ID; OS-level isolation
            // against an unrelated concurrent shutdown is not provided by the Windows API.
            var (exitCode, stdErr) = _runShutdownExe("/a");
            var cancelledAction = _pending.Action;
            _pending = null;

            if (exitCode != 0)
            {
                return Fail(localDeviceId, request.CorrelationId, "CANCEL_FAILED",
                    string.IsNullOrWhiteSpace(stdErr) ? $"shutdown.exe /a returned exit code {exitCode}." : stdErr.Trim());
            }

            return Ok(localDeviceId, request, "cancel_shutdown", "Cancelled", null, null,
                $"Scheduled {cancelledAction} abort requested via shutdown.exe /a.");
        }
    }

    private static PowerRelayResponseDto Ok(
        Guid localDeviceId,
        PowerRelayRequestDto request,
        string action,
        string status,
        int? delaySeconds,
        DateTimeOffset? scheduledForUtc,
        string message) => new()
    {
        CorrelationId = request.CorrelationId,
        ResponderDeviceId = localDeviceId,
        Success = true,
        Result = new PowerOperationStatusDto
        {
            OperationId = request.OperationId,
            TargetDeviceId = localDeviceId,
            Action = action,
            Status = status,
            DelaySeconds = delaySeconds,
            ScheduledForUtc = scheduledForUtc,
            Message = message,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            CorrelationId = request.CorrelationId
        }
    };

    private static PowerRelayResponseDto Fail(Guid localDeviceId, string corrId, string code, string message) => new()
    {
        CorrelationId = corrId,
        ResponderDeviceId = localDeviceId,
        Success = false,
        ErrorCode = code,
        ErrorMessage = message
    };

    private static bool DefaultLockWorkstation() =>
        OperatingSystem.IsWindows() && LockWorkStation();

    private static bool DefaultRequestSleep() =>
        OperatingSystem.IsWindows() && SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);

    private static (int ExitCode, string StdErr) DefaultRunShutdownExe(string arguments)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (1, "Power commands require Windows.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath()
        };

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return (1, "Failed to launch shutdown.exe.");
        }

        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(5000);
        return (proc.ExitCode, stderr);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.Bool)] bool hibernate,
        [MarshalAs(UnmanagedType.Bool)] bool forceCritical,
        [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);
}
