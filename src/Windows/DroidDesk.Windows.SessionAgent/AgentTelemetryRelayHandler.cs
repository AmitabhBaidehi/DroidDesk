using System.Collections.Concurrent;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Monitoring;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Handles authenticated, correlated telemetry relay requests directly on the paired Windows PC.
/// Enforces target-device isolation, expiry, and replay protection.
/// </summary>
public sealed class AgentTelemetryRelayHandler
{
    private readonly Guid _localDeviceId;
    private readonly WindowsTelemetryCollector _collector;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);

    public AgentTelemetryRelayHandler(Guid localDeviceId, WindowsTelemetryCollector collector)
    {
        if (localDeviceId == Guid.Empty)
        {
            throw new ArgumentException("Local device ID must be non-empty.", nameof(localDeviceId));
        }
        _localDeviceId = localDeviceId;
        _collector = collector ?? throw new ArgumentNullException(nameof(collector));
    }

    public async Task<TelemetryRelayResponseDto> HandleRequestAsync(
        TelemetryRelayRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetDeviceId != _localDeviceId)
        {
            return Fail(request.CorrelationId, "TARGET_MISMATCH", "Telemetry request is not addressed to this Windows device.");
        }

        if (request.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return Fail(request.CorrelationId, "REQUEST_EXPIRED", "Telemetry request has expired.");
        }

        if (string.IsNullOrWhiteSpace(request.CorrelationId) ||
            !_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            return Fail(request.CorrelationId, "REPLAY_REJECTED", "Duplicate or replayed correlation ID.");
        }

        try
        {
            var snapshot = await _collector.CollectAsync(
                _localDeviceId,
                request.ProcessSort,
                request.MaxProcesses,
                cancellationToken);

            return new TelemetryRelayResponseDto
            {
                CorrelationId = request.CorrelationId,
                ResponderDeviceId = _localDeviceId,
                Success = true,
                Snapshot = snapshot
            };
        }
        catch (Exception ex)
        {
            return Fail(request.CorrelationId, "COLLECTION_FAILED", $"Telemetry collection failed: {ex.Message}");
        }
        finally
        {
            PruneExpiredCorrelationIds();
        }
    }

    private TelemetryRelayResponseDto Fail(string correlationId, string code, string message) => new()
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
