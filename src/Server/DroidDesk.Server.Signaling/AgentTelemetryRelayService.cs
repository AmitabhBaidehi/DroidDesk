using System.Collections.Concurrent;
using DroidDesk.Contracts.v1;

namespace DroidDesk.Server.Signaling;

/// <summary>
/// Coordinates authenticated, isolated, correlation-checked telemetry requests
/// between the Control Plane API and paired Windows Agents.
/// Reuses the connection registry maintained by <see cref="AgentFileRelayService"/>.
/// Never falls back to collecting metrics from the API host.
/// </summary>
public sealed class AgentTelemetryRelayService
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    private sealed record PendingTelemetryRequest(
        string CorrelationId,
        Guid CallerDeviceId,
        Guid TargetDeviceId,
        DateTimeOffset ExpiresAtUtc,
        TaskCompletionSource<TelemetryRelayResponseDto> Completion);

    private readonly AgentFileRelayService _connectionRegistry;
    private readonly ConcurrentDictionary<string, PendingTelemetryRequest> _pendingRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);

    public AgentTelemetryRelayService(AgentFileRelayService connectionRegistry)
    {
        _connectionRegistry = connectionRegistry ?? throw new ArgumentNullException(nameof(connectionRegistry));
    }

    public bool IsAgentConnected(Guid deviceId) => _connectionRegistry.IsAgentConnected(deviceId);

    public async Task<TelemetryRelayResponseDto> RequestTelemetryAsync(
        TelemetryRelayRequestDto request,
        Func<string, TelemetryRelayRequestDto, Task> dispatchToConnectionAsync,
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
            throw new TimeoutException("Telemetry relay request is already expired.");
        }

        if (!_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            throw new InvalidOperationException("Duplicate or replayed CorrelationId rejected.");
        }

        var connectionId = _connectionRegistry.GetAgentConnectionId(request.TargetDeviceId);
        if (string.IsNullOrEmpty(connectionId))
        {
            return new TelemetryRelayResponseDto
            {
                CorrelationId = request.CorrelationId,
                ResponderDeviceId = request.TargetDeviceId,
                Success = false,
                ErrorCode = "AGENT_OFFLINE",
                ErrorMessage = "Paired Windows Agent is not connected."
            };
        }

        var tcs = new TaskCompletionSource<TelemetryRelayResponseDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new PendingTelemetryRequest(
            request.CorrelationId,
            request.CallerDeviceId,
            request.TargetDeviceId,
            request.ExpiresAtUtc,
            tcs);

        if (!_pendingRequests.TryAdd(request.CorrelationId, pending))
        {
            throw new InvalidOperationException("CorrelationId collision detected.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? DefaultTimeout);
        using var reg = timeoutCts.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
            }
            else
            {
                tcs.TrySetResult(new TelemetryRelayResponseDto
                {
                    CorrelationId = request.CorrelationId,
                    ResponderDeviceId = request.TargetDeviceId,
                    Success = false,
                    ErrorCode = "TELEMETRY_TIMEOUT",
                    ErrorMessage = "Timed out waiting for telemetry from Windows Agent."
                });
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

    public bool CompleteTelemetry(Guid authenticatedResponderId, TelemetryRelayResponseDto response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (!_pendingRequests.TryGetValue(response.CorrelationId, out var pending))
        {
            return false;
        }

        // Strict target-device isolation: reject spoofed responses from unrelated devices.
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
                removed.Completion.TrySetResult(new TelemetryRelayResponseDto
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
}
