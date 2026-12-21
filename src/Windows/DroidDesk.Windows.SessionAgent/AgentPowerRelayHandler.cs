using System.Collections.Concurrent;
using DroidDesk.Contracts.v1;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Handles authenticated, correlated power relay requests on the paired Windows PC.
/// Enforces target-device isolation, expiry, and replay protection.
/// </summary>
public sealed class AgentPowerRelayHandler
{
    private readonly Guid _localDeviceId;
    private readonly WindowsPowerExecutor _executor;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);

    public AgentPowerRelayHandler(Guid localDeviceId, WindowsPowerExecutor executor)
    {
        if (localDeviceId == Guid.Empty)
        {
            throw new ArgumentException("Local device ID must be non-empty.", nameof(localDeviceId));
        }
        _localDeviceId = localDeviceId;
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    }

    public PowerRelayResponseDto HandleRequest(PowerRelayRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetDeviceId != _localDeviceId)
        {
            return Fail(request.CorrelationId, "TARGET_MISMATCH", "Power request is not addressed to this Windows device.");
        }

        if (request.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return Fail(request.CorrelationId, "REQUEST_EXPIRED", "Power request has expired.");
        }

        if (string.IsNullOrWhiteSpace(request.CorrelationId) ||
            !_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            return Fail(request.CorrelationId, "REPLAY_REJECTED", "Duplicate or replayed correlation ID.");
        }

        try
        {
            Console.WriteLine($"[PowerAudit] start corr={request.CorrelationId} op={request.OperationId} caller={request.CallerDeviceId} action={request.Action} delay={request.DelaySeconds} confirmed={request.Confirmed}");
            var resp = _executor.Execute(_localDeviceId, request);
            Console.WriteLine($"[PowerAudit] end corr={request.CorrelationId} op={request.OperationId} ok={resp.Success} status={resp.Result?.Status ?? resp.ErrorCode}");
            return resp;
        }
        finally
        {
            PruneExpiredCorrelationIds();
        }
    }

    private PowerRelayResponseDto Fail(string correlationId, string code, string message) => new()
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
}
