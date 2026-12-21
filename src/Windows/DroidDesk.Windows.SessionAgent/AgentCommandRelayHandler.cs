using System.Collections.Concurrent;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Commands;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Executes authenticated, correlated allowlisted command requests on the paired Windows PC
/// strictly through <see cref="AllowlistedCommandExecutor"/> with replay protection,
/// target device isolation, optional session authorization, and disconnect cleanup.
/// </summary>
public sealed class AgentCommandRelayHandler : IDisposable
{
    private readonly Guid _localDeviceId;
    private readonly AllowlistedCommandExecutor _executor;
    private readonly Func<Guid, Guid, bool>? _sessionAuthorizer;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, (Guid CallerDeviceId, Guid SessionId)> _activeOwners = new();

    public AgentCommandRelayHandler(
        Guid localDeviceId,
        AllowlistedCommandExecutor executor,
        Func<Guid, Guid, bool>? sessionAuthorizer = null)
    {
        if (localDeviceId == Guid.Empty)
        {
            throw new ArgumentException("Local device ID must be non-empty.", nameof(localDeviceId));
        }
        _localDeviceId = localDeviceId;
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _sessionAuthorizer = sessionAuthorizer;
    }

    public async Task<CommandRelayResponseDto> HandleRequestAsync(
        CommandRelayRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetDeviceId != _localDeviceId)
        {
            return Fail(request.CorrelationId, "TARGET_MISMATCH", "Command is not addressed to this Windows device.");
        }

        if (request.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return Fail(request.CorrelationId, "REQUEST_EXPIRED", "Command request has expired.");
        }

        if (string.IsNullOrWhiteSpace(request.CorrelationId) ||
            !_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            return Fail(request.CorrelationId, "REPLAY_REJECTED", "Duplicate or replayed correlation ID.");
        }

        if (_sessionAuthorizer is not null && !_sessionAuthorizer(request.CallerDeviceId, request.SessionId))
        {
            return Fail(request.CorrelationId, "SESSION_UNAUTHORIZED", "Caller is not authorized for this session.");
        }

        try
        {
            if (request.IsCancel)
            {
                if (_activeOwners.TryGetValue(request.CommandId, out var owner))
                {
                    if (owner.CallerDeviceId != request.CallerDeviceId || owner.SessionId != request.SessionId)
                    {
                        return Fail(request.CorrelationId, "COMMAND_UNAUTHORIZED", "Cannot cancel another device's command.");
                    }
                    var cancelled = await _executor.CancelAsync(request.CommandId, cancellationToken);
                    Console.WriteLine($"[CommandAudit] corr={request.CorrelationId} cmd={request.CommandId} caller={request.CallerDeviceId} op=cancel result={cancelled}");
                    return new CommandRelayResponseDto
                    {
                        CorrelationId = request.CorrelationId,
                        ResponderDeviceId = _localDeviceId,
                        Success = true,
                        Result = new CommandStatusDto
                        {
                            CommandId = request.CommandId,
                            SessionId = request.SessionId,
                            CommandKey = request.CommandKey,
                            State = cancelled ? CommandExecutionState.Cancelled : CommandExecutionState.Failed,
                            StandardError = cancelled ? "Command cancelled." : "Command is not running.",
                            RequestedAtUtc = DateTimeOffset.UtcNow,
                            CompletedAtUtc = DateTimeOffset.UtcNow
                        }
                    };
                }

                return Fail(request.CorrelationId, "NOT_FOUND", "Running command not found.");
            }

            _activeOwners[request.CommandId] = (request.CallerDeviceId, request.SessionId);
            Console.WriteLine($"[CommandAudit] start corr={request.CorrelationId} cmd={request.CommandId} caller={request.CallerDeviceId} key={request.CommandKey}");
            try
            {
                var result = await _executor.ExecuteWithIdAsync(
                    request.CommandId,
                    new ExecuteCommandRequest
                    {
                        SessionId = request.SessionId,
                        CommandKey = request.CommandKey,
                        Parameters = request.Parameters
                    },
                    cancellationToken);

                Console.WriteLine($"[CommandAudit] end corr={request.CorrelationId} cmd={request.CommandId} state={result.State} exit={result.ExitCode}");
                return new CommandRelayResponseDto
                {
                    CorrelationId = request.CorrelationId,
                    ResponderDeviceId = _localDeviceId,
                    Success = result.State != CommandExecutionState.Rejected,
                    ErrorCode = result.State == CommandExecutionState.Rejected ? "COMMAND_REJECTED" : null,
                    ErrorMessage = result.State == CommandExecutionState.Rejected ? result.StandardError : null,
                    Result = result
                };
            }
            finally
            {
                _activeOwners.TryRemove(request.CommandId, out _);
            }
        }
        finally
        {
            PruneExpiredCorrelationIds();
        }
    }

    public void HandleDisconnect()
    {
        _executor.CancelAll();
        _activeOwners.Clear();
    }

    private CommandRelayResponseDto Fail(string correlationId, string code, string message) => new()
    {
        CorrelationId = correlationId,
        ResponderDeviceId = _localDeviceId,
        Success = false,
        ErrorCode = code,
        ErrorMessage = message
    };

    private void PruneExpiredCorrelationIds()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (corrId, exp) in _seenCorrelationIds)
        {
            if (exp <= now)
            {
                _seenCorrelationIds.TryRemove(corrId, out _);
            }
        }
    }

    public void Dispose()
    {
        HandleDisconnect();
    }
}
