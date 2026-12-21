using System.Collections.Concurrent;
using DroidDesk.Contracts.v1;

namespace DroidDesk.Server.Signaling;

/// <summary>
/// Coordinates authenticated, isolated, correlation-checked command-execution relays
/// between the Control Plane API and paired Windows Agents.
/// Reuses the connection registry maintained by <see cref="AgentFileRelayService"/>.
/// </summary>
public sealed class AgentCommandRelayService
{
    public static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan CompletedJobRetention = TimeSpan.FromMinutes(10);

    private sealed record PendingCommandRequest(
        string CorrelationId,
        Guid CallerDeviceId,
        Guid TargetDeviceId,
        Guid SessionId,
        DateTimeOffset ExpiresAtUtc,
        TaskCompletionSource<CommandRelayResponseDto> Completion);

    private sealed class TrackedCommandJob
    {
        public required Guid CommandId { get; init; }
        public required string CorrelationId { get; init; }
        public required Guid CallerDeviceId { get; init; }
        public required Guid TargetDeviceId { get; init; }
        public required Guid SessionId { get; init; }
        public required string CommandKey { get; init; }
        public required DateTimeOffset RequestedAtUtc { get; init; }
        public required DateTimeOffset ExpiresAtUtc { get; init; }
        public CommandStatusDto Status { get; set; } = default!;
        public bool CancelRequested { get; set; }
    }

    public sealed record CommandJobLookupResult(
        bool Found,
        bool Authorized,
        CommandStatusDto? Status);

    public sealed record CommandCancelCheckResult(
        bool Found,
        bool Authorized,
        bool AlreadyCompleted,
        bool AlreadyCancelled,
        Guid SessionId,
        string? CommandKey);

    private readonly AgentFileRelayService _connectionRegistry;
    private readonly ConcurrentDictionary<string, PendingCommandRequest> _pendingRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, TrackedCommandJob> _jobs = new();
    private readonly object _jobLock = new();

    public AgentCommandRelayService(AgentFileRelayService connectionRegistry)
    {
        _connectionRegistry = connectionRegistry ?? throw new ArgumentNullException(nameof(connectionRegistry));
    }

    public bool IsAgentConnected(Guid deviceId) => _connectionRegistry.IsAgentConnected(deviceId);

    public Task<CommandRelayResponseDto> StartCommandAsync(
        CommandRelayRequestDto request,
        Func<string, CommandRelayRequestDto, Task> dispatchToConnectionAsync,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(dispatchToConnectionAsync);

        if (string.IsNullOrWhiteSpace(request.CorrelationId))
        {
            throw new ArgumentException("CorrelationId is required.", nameof(request));
        }

        if (request.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return Task.FromResult(new CommandRelayResponseDto
            {
                CorrelationId = request.CorrelationId,
                ResponderDeviceId = request.TargetDeviceId,
                Success = false,
                ErrorCode = "REQUEST_EXPIRED",
                ErrorMessage = "Command relay request is already expired."
            });
        }

        if (!_connectionRegistry.IsAgentConnected(request.TargetDeviceId))
        {
            return Task.FromResult(new CommandRelayResponseDto
            {
                CorrelationId = request.CorrelationId,
                ResponderDeviceId = request.TargetDeviceId,
                Success = false,
                ErrorCode = "AGENT_OFFLINE",
                ErrorMessage = "Paired Windows Agent is not connected."
            });
        }

        var now = DateTimeOffset.UtcNow;
        var initialStatus = new CommandStatusDto
        {
            CommandId = request.CommandId,
            SessionId = request.SessionId,
            CommandKey = request.CommandKey,
            State = CommandExecutionState.Running,
            RequestedAtUtc = now
        };

        var job = new TrackedCommandJob
        {
            CommandId = request.CommandId,
            CorrelationId = request.CorrelationId,
            CallerDeviceId = request.CallerDeviceId,
            TargetDeviceId = request.TargetDeviceId,
            SessionId = request.SessionId,
            CommandKey = request.CommandKey,
            RequestedAtUtc = now,
            ExpiresAtUtc = request.ExpiresAtUtc,
            Status = initialStatus
        };

        if (!_jobs.TryAdd(request.CommandId, job))
        {
            return Task.FromResult(new CommandRelayResponseDto
            {
                CorrelationId = request.CorrelationId,
                ResponderDeviceId = request.TargetDeviceId,
                Success = false,
                ErrorCode = "DUPLICATE_COMMAND_ID",
                ErrorMessage = "A command with this ID already exists."
            });
        }

        // Dispatch on the background thread pool so the HTTP execute endpoint can return 202 immediately.
        _ = Task.Run(async () =>
        {
            try
            {
                var resp = await SendCommandAsync(
                    request,
                    dispatchToConnectionAsync,
                    timeout ?? DefaultCommandTimeout,
                    CancellationToken.None);

                lock (_jobLock)
                {
                    if (resp.Result is not null)
                    {
                        if (job.Status.State != CommandExecutionState.Cancelled)
                        {
                            job.Status = resp.Result;
                        }
                    }
                    else if (!resp.Success && job.Status.State == CommandExecutionState.Running)
                    {
                        job.Status = job.Status with
                        {
                            State = resp.ErrorCode == "REQUEST_CANCELLED"
                                ? CommandExecutionState.Cancelled
                                : CommandExecutionState.Failed,
                            StandardError = resp.ErrorMessage ?? resp.ErrorCode ?? "Command failed on Windows Agent.",
                            CompletedAtUtc = DateTimeOffset.UtcNow
                        };
                    }
                }
            }
            catch (TimeoutException)
            {
                lock (_jobLock)
                {
                    if (job.Status.State == CommandExecutionState.Running)
                    {
                        job.Status = job.Status with
                        {
                            State = CommandExecutionState.Failed,
                            StandardError = "Command timed out waiting for Windows Agent.",
                            CompletedAtUtc = DateTimeOffset.UtcNow
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                lock (_jobLock)
                {
                    if (job.Status.State == CommandExecutionState.Running)
                    {
                        job.Status = job.Status with
                        {
                            State = CommandExecutionState.Failed,
                            StandardError = $"Command relay error: {ex.Message}",
                            CompletedAtUtc = DateTimeOffset.UtcNow
                        };
                    }
                }
            }
            finally
            {
                PruneExpiredJobs();
            }
        });

        return Task.FromResult(new CommandRelayResponseDto
        {
            CorrelationId = request.CorrelationId,
            ResponderDeviceId = request.TargetDeviceId,
            Success = true,
            Result = initialStatus
        });
    }

    public CommandJobLookupResult GetCommandStatus(Guid callerDeviceId, Guid targetDeviceId, Guid commandId)
    {
        PruneExpiredJobs();
        if (!_jobs.TryGetValue(commandId, out var job))
        {
            return new CommandJobLookupResult(false, false, null);
        }

        if (job.CallerDeviceId != callerDeviceId || job.TargetDeviceId != targetDeviceId)
        {
            return new CommandJobLookupResult(true, false, null);
        }

        lock (_jobLock)
        {
            return new CommandJobLookupResult(true, true, job.Status);
        }
    }

    public CommandCancelCheckResult CheckCancelEligibility(Guid callerDeviceId, Guid targetDeviceId, Guid commandId)
    {
        if (!_jobs.TryGetValue(commandId, out var job))
        {
            return new CommandCancelCheckResult(false, false, false, false, Guid.Empty, null);
        }

        if (job.CallerDeviceId != callerDeviceId || job.TargetDeviceId != targetDeviceId)
        {
            return new CommandCancelCheckResult(true, false, false, false, Guid.Empty, null);
        }

        lock (_jobLock)
        {
            if (job.Status.State == CommandExecutionState.Cancelled || job.CancelRequested)
            {
                return new CommandCancelCheckResult(true, true, true, true, job.SessionId, job.CommandKey);
            }

            var isTerminal = job.Status.State is CommandExecutionState.Succeeded
                or CommandExecutionState.Failed
                or CommandExecutionState.Rejected;
            if (isTerminal)
            {
                return new CommandCancelCheckResult(true, true, true, false, job.SessionId, job.CommandKey);
            }

            job.CancelRequested = true;
            return new CommandCancelCheckResult(true, true, false, false, job.SessionId, job.CommandKey);
        }
    }

    public void MarkCancelled(Guid commandId, CommandStatusDto? agentStatus)
    {
        if (!_jobs.TryGetValue(commandId, out var job))
        {
            return;
        }

        lock (_jobLock)
        {
            job.Status = agentStatus ?? job.Status with
            {
                State = CommandExecutionState.Cancelled,
                StandardError = "Command cancelled.",
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }
    }

    public void ClearCancelFlagIfFailed(Guid commandId)
    {
        if (!_jobs.TryGetValue(commandId, out var job))
        {
            return;
        }

        lock (_jobLock)
        {
            if (job.Status.State == CommandExecutionState.Running)
            {
                job.CancelRequested = false;
            }
        }
    }

    public async Task<CommandRelayResponseDto> SendCommandAsync(
        CommandRelayRequestDto request,
        Func<string, CommandRelayRequestDto, Task> dispatchToConnectionAsync,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(dispatchToConnectionAsync);

        if (string.IsNullOrWhiteSpace(request.CorrelationId))
        {
            throw new ArgumentException("CorrelationId is required.", nameof(request));
        }

        if (request.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            throw new TimeoutException("Command relay request is already expired.");
        }

        if (!_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            throw new InvalidOperationException("Duplicate or replayed CorrelationId rejected.");
        }

        var connectionId = _connectionRegistry.GetAgentConnectionId(request.TargetDeviceId);
        if (string.IsNullOrEmpty(connectionId))
        {
            return new CommandRelayResponseDto
            {
                CorrelationId = request.CorrelationId,
                ResponderDeviceId = request.TargetDeviceId,
                Success = false,
                ErrorCode = "AGENT_OFFLINE",
                ErrorMessage = "Paired Windows Agent is not connected."
            };
        }

        var tcs = new TaskCompletionSource<CommandRelayResponseDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new PendingCommandRequest(
            request.CorrelationId,
            request.CallerDeviceId,
            request.TargetDeviceId,
            request.SessionId,
            request.ExpiresAtUtc,
            tcs);

        if (!_pendingRequests.TryAdd(request.CorrelationId, pending))
        {
            throw new InvalidOperationException("CorrelationId collision detected.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? DefaultCommandTimeout);
        using var reg = timeoutCts.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
            }
            else
            {
                tcs.TrySetException(new TimeoutException($"Command relay request {request.CorrelationId} timed out."));
            }
        });

        try
        {
            await dispatchToConnectionAsync(connectionId, request);
            return await tcs.Task;
        }
        finally
        {
            _pendingRequests.TryRemove(request.CorrelationId, out _);
            PruneExpiredCorrelationIds();
        }
    }

    public bool CompleteCommand(Guid authenticatedResponderId, CommandRelayResponseDto response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (!_pendingRequests.TryGetValue(response.CorrelationId, out var pending))
        {
            return false;
        }

        // Strict target-device isolation: reject spoofed responses from any other device.
        if (authenticatedResponderId == Guid.Empty || authenticatedResponderId != pending.TargetDeviceId)
        {
            return false;
        }

        if (_pendingRequests.TryRemove(response.CorrelationId, out var removed))
        {
            return removed.Completion.TrySetResult(response with { ResponderDeviceId = authenticatedResponderId });
        }

        return false;
    }

    public void CancelPendingForDevice(Guid deviceId)
    {
        foreach (var (corrId, pending) in _pendingRequests)
        {
            if (pending.TargetDeviceId == deviceId && _pendingRequests.TryRemove(corrId, out var removed))
            {
                removed.Completion.TrySetResult(new CommandRelayResponseDto
                {
                    CorrelationId = corrId,
                    ResponderDeviceId = deviceId,
                    Success = false,
                    ErrorCode = "AGENT_DISCONNECTED",
                    ErrorMessage = "Paired Windows Agent disconnected."
                });
            }
        }
    }

    private void PruneExpiredCorrelationIds()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (corrId, expires) in _seenCorrelationIds)
        {
            if (expires <= now)
            {
                _seenCorrelationIds.TryRemove(corrId, out _);
            }
        }
    }

    private void PruneExpiredJobs()
    {
        var cutoff = DateTimeOffset.UtcNow - CompletedJobRetention;
        foreach (var (cmdId, job) in _jobs)
        {
            DateTimeOffset? completedAt;
            lock (_jobLock)
            {
                completedAt = job.Status.CompletedAtUtc;
            }

            if (completedAt.HasValue && completedAt.Value <= cutoff)
            {
                _jobs.TryRemove(cmdId, out _);
            }
        }
    }
}
