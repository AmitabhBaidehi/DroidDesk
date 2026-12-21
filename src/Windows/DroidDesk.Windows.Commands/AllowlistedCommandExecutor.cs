using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Contracts;

namespace DroidDesk.Windows.Commands;

/// <summary>
/// Hardened allowlist-only command executor running predefined, read-only profiles
/// on the Windows Agent with strict parameter validation, timeouts, output caps,
/// concurrency limits, and full process-tree cancellation.
/// </summary>
public sealed class AllowlistedCommandExecutor : IAllowlistedCommandExecutor
{
    public const int MaxOutputBytes = 16 * 1024;
    public const int MaxConcurrentCommands = 3;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private static readonly char[] ForbiddenMetacharacters =
        [';', '|', '&', '`', '$', '>', '<', '\n', '\r', '\0', '"', '\''];

    private static readonly HashSet<string> SafeEnvironmentKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "SystemRoot", "WINDIR", "PATH", "TEMP", "TMP",
        "USERNAME", "USERDOMAIN", "COMPUTERNAME", "OS", "PROCESSOR_ARCHITECTURE",
        "PATHEXT", "ComSpec", "PSModulePath"
    };

    private static readonly IReadOnlyList<CommandProfileDto> Profiles =
    [
        new() { Key = "whoami", Title = "Who Am I", Description = "Show the Windows account running the Agent.", RequiresConfirmation = false, TimeoutSeconds = 10 },
        new() { Key = "hostname", Title = "Hostname", Description = "Display the Windows PC computer name.", RequiresConfirmation = false, TimeoutSeconds = 10 },
        new() { Key = "ipconfig", Title = "Network Config", Description = "Show IP network adapter configuration.", RequiresConfirmation = false, TimeoutSeconds = 10 },
        new() { Key = "system.uptime", Title = "System Uptime", Description = "Display how long Windows has been running.", RequiresConfirmation = false, TimeoutSeconds = 5 },
        new() { Key = "service.health", Title = "Agent Health", Description = "Report Windows Agent runtime status.", RequiresConfirmation = false, TimeoutSeconds = 5 },
        new() { Key = "get_processes", Title = "Running Processes", Description = "Read-only list of top 30 processes by memory.", RequiresConfirmation = false, TimeoutSeconds = 10 },
        new() { Key = "get_services", Title = "Windows Services", Description = "Read-only list of top 30 Windows services.", RequiresConfirmation = true, TimeoutSeconds = 15 },
        new() { Key = "get_computer_info", Title = "System Info", Description = "Bounded OS and hardware summary (systeminfo).", RequiresConfirmation = true, TimeoutSeconds = 20 },
        new() { Key = "diagnostic.delay", Title = "Cancel Test (10s)", Description = "Harmless 10-second wait for testing cancellation.", RequiresConfirmation = false, TimeoutSeconds = 15 }
    ];

    private static readonly Dictionary<string, CommandProfileDto> ProfileMap =
        Profiles.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _activeCancellations = new();

    public static IReadOnlyList<CommandProfileDto> GetSupportedProfiles() => Profiles;

    public bool IsCommandAllowed(string commandKey) =>
        !string.IsNullOrWhiteSpace(commandKey) && ProfileMap.ContainsKey(commandKey.Trim());

    public Task<CommandStatusDto> ExecuteAsync(ExecuteCommandRequest request, CancellationToken cancellationToken = default) =>
        ExecuteWithIdAsync(Guid.NewGuid(), request, cancellationToken);

    public async Task<CommandStatusDto> ExecuteWithIdAsync(
        Guid commandId,
        ExecuteCommandRequest request,
        CancellationToken cancellationToken = default)
    {
        var requestedAt = DateTimeOffset.UtcNow;
        var key = request.CommandKey?.Trim() ?? string.Empty;

        if (!ProfileMap.TryGetValue(key, out var profile))
        {
            return new CommandStatusDto
            {
                CommandId = commandId,
                SessionId = request.SessionId,
                CommandKey = key,
                State = CommandExecutionState.Rejected,
                StandardError = "Command profile is not in the allowlist.",
                RequestedAtUtc = requestedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }

        if (!ValidateParameters(request.Parameters, out var paramError))
        {
            return new CommandStatusDto
            {
                CommandId = commandId,
                SessionId = request.SessionId,
                CommandKey = key,
                State = CommandExecutionState.Rejected,
                StandardError = paramError,
                RequestedAtUtc = requestedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }

        if (_activeCancellations.Count >= MaxConcurrentCommands)
        {
            return new CommandStatusDto
            {
                CommandId = commandId,
                SessionId = request.SessionId,
                CommandKey = key,
                State = CommandExecutionState.Rejected,
                StandardError = "Maximum concurrent command executions reached.",
                RequestedAtUtc = requestedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }

        using var cmdCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cmdCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(profile.TimeoutSeconds, 1, 30)));
        if (!_activeCancellations.TryAdd(commandId, cmdCts))
        {
            return new CommandStatusDto
            {
                CommandId = commandId,
                SessionId = request.SessionId,
                CommandKey = key,
                State = CommandExecutionState.Rejected,
                StandardError = "Duplicate command identifier.",
                RequestedAtUtc = requestedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }

        try
        {
            return key.ToLowerInvariant() switch
            {
                "system.uptime" => Succeeded(commandId, request.SessionId, key, requestedAt,
                    $"Uptime: {TimeSpan.FromMilliseconds(Environment.TickCount64):d\\.hh\\:mm\\:ss}"),
                "service.health" => Succeeded(commandId, request.SessionId, key, requestedAt,
                    $"Healthy • Host={Environment.MachineName} • OS={Environment.OSVersion} • ActiveCommands={_activeCancellations.Count}"),
                "get_processes" => Succeeded(commandId, request.SessionId, key, requestedAt, BuildTopProcessesOutput()),
                "diagnostic.delay" => await RunDiagnosticDelayAsync(commandId, request.SessionId, key, requestedAt, cmdCts.Token),
                "whoami" => await RunProcessAsync(commandId, request.SessionId, key, requestedAt, "whoami.exe", [], cmdCts.Token),
                "hostname" => await RunProcessAsync(commandId, request.SessionId, key, requestedAt, "hostname.exe", [], cmdCts.Token),
                "ipconfig" => await RunProcessAsync(commandId, request.SessionId, key, requestedAt, "ipconfig.exe", [], cmdCts.Token),
                "get_computer_info" => await RunProcessAsync(commandId, request.SessionId, key, requestedAt, "systeminfo.exe", [], cmdCts.Token),
                "get_services" => await RunProcessAsync(
                    commandId,
                    request.SessionId,
                    key,
                    requestedAt,
                    "powershell.exe",
                    ["-NoProfile", "-NonInteractive", "-Command", "Get-Service | Select-Object -First 30 Name,Status,DisplayName | Format-Table -AutoSize | Out-String -Width 120"],
                    cmdCts.Token),
                _ => new CommandStatusDto
                {
                    CommandId = commandId,
                    SessionId = request.SessionId,
                    CommandKey = key,
                    State = CommandExecutionState.Rejected,
                    StandardError = "Command profile is not supported.",
                    RequestedAtUtc = requestedAt,
                    CompletedAtUtc = DateTimeOffset.UtcNow
                }
            };
        }
        catch (OperationCanceledException)
        {
            var timedOut = !cancellationToken.IsCancellationRequested && cmdCts.IsCancellationRequested;
            return new CommandStatusDto
            {
                CommandId = commandId,
                SessionId = request.SessionId,
                CommandKey = key,
                State = CommandExecutionState.Cancelled,
                StandardError = timedOut ? "Command execution timed out." : "Command execution was cancelled.",
                RequestedAtUtc = requestedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            return new CommandStatusDto
            {
                CommandId = commandId,
                SessionId = request.SessionId,
                CommandKey = key,
                State = CommandExecutionState.Failed,
                StandardError = $"Execution failed: {ex.GetType().Name}",
                RequestedAtUtc = requestedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }
        finally
        {
            _activeCancellations.TryRemove(commandId, out _);
        }
    }

    public Task<bool> CancelAsync(Guid commandId, CancellationToken cancellationToken = default)
    {
        if (_activeCancellations.TryGetValue(commandId, out var cts))
        {
            try
            {
                cts.Cancel();
                return Task.FromResult(true);
            }
            catch (ObjectDisposedException)
            {
                return Task.FromResult(false);
            }
        }
        return Task.FromResult(false);
    }

    public void CancelAll()
    {
        foreach (var (_, cts) in _activeCancellations)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    private static bool ValidateParameters(IReadOnlyDictionary<string, string>? parameters, out string? error)
    {
        error = null;
        if (parameters is null || parameters.Count == 0)
        {
            return true;
        }

        // Predefined read-only profiles accept zero user-supplied shell parameters.
        foreach (var (k, v) in parameters)
        {
            if (string.IsNullOrWhiteSpace(k) ||
                k.IndexOfAny(ForbiddenMetacharacters) >= 0 ||
                (v is not null && v.IndexOfAny(ForbiddenMetacharacters) >= 0))
            {
                error = "Parameters contain forbidden characters.";
                return false;
            }
        }

        error = "This command profile does not accept arbitrary parameters.";
        return false;
    }

    private static string BuildTopProcessesOutput()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{"PID",7}  {"MEM (MB)",9}  NAME");
        sb.AppendLine(new string('-', 44));

        var procs = Process.GetProcesses()
            .Select(p =>
            {
                try { return (p.Id, MemMb: p.WorkingSet64 / (1024.0 * 1024.0), Name: p.ProcessName); }
                catch { return (p.Id, MemMb: 0.0, Name: "?"); }
                finally { p.Dispose(); }
            })
            .OrderByDescending(x => x.MemMb)
            .Take(30);

        foreach (var p in procs)
        {
            sb.AppendLine($"{p.Id,7}  {p.MemMb,9:F1}  {p.Name}");
        }
        return TruncateOutput(sb.ToString());
    }

    private static async Task<CommandStatusDto> RunDiagnosticDelayAsync(
        Guid commandId,
        Guid sessionId,
        string key,
        DateTimeOffset requestedAt,
        CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        return Succeeded(commandId, sessionId, key, requestedAt, "Diagnostic 10s delay completed.");
    }

    private static async Task<CommandStatusDto> RunProcessAsync(
        Guid commandId,
        Guid sessionId,
        string key,
        DateTimeOffset requestedAt,
        string executable,
        string[] args,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // Sanitize environment variables.
        var existingKeys = psi.Environment.Keys.ToList();
        foreach (var envKey in existingKeys)
        {
            if (!SafeEnvironmentKeys.Contains(envKey))
            {
                psi.Environment.Remove(envKey);
            }
        }

        using var proc = new Process { StartInfo = psi };
        if (!proc.Start())
        {
            throw new InvalidOperationException("Failed to start process.");
        }

        using var cancelReg = ct.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch { }
        });

        var stdoutTask = ReadBoundedAsync(proc.StandardOutput, MaxOutputBytes, ct);
        var stderrTask = ReadBoundedAsync(proc.StandardError, 4096, ct);
        await proc.WaitForExitAsync(ct);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        return new CommandStatusDto
        {
            CommandId = commandId,
            SessionId = sessionId,
            CommandKey = key,
            State = proc.ExitCode == 0 ? CommandExecutionState.Succeeded : CommandExecutionState.Failed,
            ExitCode = proc.ExitCode,
            StandardOutput = stdout,
            StandardError = string.IsNullOrWhiteSpace(stderr) ? null : stderr,
            RequestedAtUtc = requestedAt,
            CompletedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int maxBytes, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buffer = new char[1024];
        int totalChars = 0;
        bool truncated = false;

        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
            if (read <= 0)
            {
                break;
            }

            int remaining = maxBytes - totalChars;
            if (remaining <= 0)
            {
                truncated = true;
                break;
            }

            if (read > remaining)
            {
                sb.Append(buffer, 0, remaining);
                truncated = true;
                break;
            }

            sb.Append(buffer, 0, read);
            totalChars += read;
        }

        if (truncated)
        {
            sb.AppendLine();
            sb.Append("[output truncated]");
        }

        return sb.ToString().TrimEnd();
    }

    private static string TruncateOutput(string text)
    {
        if (text.Length <= MaxOutputBytes)
        {
            return text.TrimEnd();
        }
        return text[..MaxOutputBytes].TrimEnd() + Environment.NewLine + "[output truncated]";
    }

    private static CommandStatusDto Succeeded(
        Guid commandId,
        Guid sessionId,
        string key,
        DateTimeOffset requestedAt,
        string output) => new()
    {
        CommandId = commandId,
        SessionId = sessionId,
        CommandKey = key,
        State = CommandExecutionState.Succeeded,
        ExitCode = 0,
        StandardOutput = output,
        RequestedAtUtc = requestedAt,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };
}
