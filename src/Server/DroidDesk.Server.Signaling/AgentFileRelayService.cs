using System.Collections.Concurrent;
using System.Threading.Channels;
using DroidDesk.Contracts.v1;

namespace DroidDesk.Server.Signaling;

/// <summary>
/// Coordinates authenticated, isolated, correlation-checked file-operation relays
/// and bounded-backpressure download streams between the Control Plane API and paired Windows Agents.
/// </summary>
public sealed class AgentFileRelayService
{
    public const int DefaultDownloadChannelCapacity = 8; // 8 * 64 KiB = 512 KiB max buffered per stream
    public const int MaxRawChunkBytes = 64 * 1024;
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);

    private sealed record PendingRelayRequest(
        string CorrelationId,
        Guid CallerDeviceId,
        Guid TargetDeviceId,
        Guid SessionId,
        DateTimeOffset ExpiresAtUtc,
        TaskCompletionSource<FileRelayResponseDto> Completion);

    private sealed class ActiveDownloadStream
    {
        public required Guid TransferId { get; init; }
        public required Guid CallerDeviceId { get; init; }
        public required Guid TargetDeviceId { get; init; }
        public required Guid SessionId { get; init; }
        public required Channel<FileRelayChunkDto> Channel { get; init; }
        public int ExpectedNextChunkIndex { get; set; }
        public object SequenceLock { get; } = new();
    }

    private readonly ConcurrentDictionary<Guid, string> _deviceConnections = new();
    private readonly ConcurrentDictionary<string, Guid> _connectionDevices = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingRelayRequest> _pendingRequests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, ActiveDownloadStream> _activeDownloads = new();

    public void RegisterAgentConnection(Guid deviceId, string connectionId)
    {
        if (deviceId == Guid.Empty || string.IsNullOrWhiteSpace(connectionId))
        {
            throw new ArgumentException("Valid deviceId and connectionId are required.");
        }

        // Replace prior connection for this device if reconnecting.
        if (_deviceConnections.TryGetValue(deviceId, out var oldConnId) &&
            !string.Equals(oldConnId, connectionId, StringComparison.Ordinal))
        {
            _connectionDevices.TryRemove(oldConnId, out _);
        }

        _deviceConnections[deviceId] = connectionId;
        _connectionDevices[connectionId] = deviceId;
    }

    public void UnregisterConnection(string connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        if (!_connectionDevices.TryRemove(connectionId, out var deviceId))
        {
            return;
        }

        // Only remove device mapping if it still points to this connection (avoid clobbering a newer reconnect).
        if (_deviceConnections.TryGetValue(deviceId, out var currentConnId) &&
            string.Equals(currentConnId, connectionId, StringComparison.Ordinal))
        {
            _deviceConnections.TryRemove(deviceId, out _);
            CancelPendingForDevice(deviceId, "AGENT_DISCONNECTED", "Paired Windows Agent disconnected.");
        }
    }

    public bool IsAgentConnected(Guid deviceId) => _deviceConnections.ContainsKey(deviceId);

    public string? GetAgentConnectionId(Guid deviceId) =>
        _deviceConnections.TryGetValue(deviceId, out var connId) ? connId : null;

    public async Task<FileRelayResponseDto> SendRequestAsync(
        FileRelayRequestDto request,
        Func<string, FileRelayRequestDto, Task> dispatchToConnectionAsync,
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
            throw new TimeoutException("Relay request is already expired.");
        }

        if (!_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            throw new InvalidOperationException("Duplicate or replayed CorrelationId rejected.");
        }

        if (!_deviceConnections.TryGetValue(request.TargetDeviceId, out var connectionId))
        {
            throw new InvalidOperationException("AGENT_OFFLINE: Target Windows Agent is not connected.");
        }

        var tcs = new TaskCompletionSource<FileRelayResponseDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new PendingRelayRequest(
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

        var effectiveTimeout = timeout ?? DefaultRequestTimeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);

        using var reg = timeoutCts.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
            }
            else
            {
                tcs.TrySetException(new TimeoutException($"Relay request {request.CorrelationId} timed out."));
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

    public bool CompleteRequest(Guid authenticatedResponderId, FileRelayResponseDto response)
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

    public ChannelReader<FileRelayChunkDto> OpenDownloadStream(
        Guid transferId,
        Guid callerDeviceId,
        Guid targetDeviceId,
        Guid sessionId,
        int capacity = DefaultDownloadChannelCapacity)
    {
        var channel = Channel.CreateBounded<FileRelayChunkDto>(new BoundedChannelOptions(Math.Max(1, capacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

        var active = new ActiveDownloadStream
        {
            TransferId = transferId,
            CallerDeviceId = callerDeviceId,
            TargetDeviceId = targetDeviceId,
            SessionId = sessionId,
            Channel = channel
        };
        if (!_activeDownloads.TryAdd(transferId, active))
        {
            throw new InvalidOperationException("TransferId already exists.");
        }

        return channel.Reader;
    }

    public async Task<bool> DeliverDownloadChunkAsync(
        Guid authenticatedSenderId,
        FileRelayChunkDto chunk,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);

        if (!_activeDownloads.TryGetValue(chunk.TransferId, out var active))
        {
            return false;
        }

        // Enforce strict device & session ownership on every chunk.
        if (authenticatedSenderId != active.TargetDeviceId ||
            chunk.TargetDeviceId != active.TargetDeviceId ||
            chunk.SessionId != active.SessionId ||
            chunk.CallerDeviceId != active.CallerDeviceId)
        {
            return false;
        }

        if (chunk.ChunkIndex < 0)
        {
            return false;
        }

        lock (active.SequenceLock)
        {
            if (chunk.ChunkIndex != active.ExpectedNextChunkIndex)
            {
                CloseDownloadStream(chunk.TransferId, new InvalidDataException("Out-of-order or duplicate download chunk received."));
                return false;
            }
            active.ExpectedNextChunkIndex++;
        }

        if (!string.IsNullOrEmpty(chunk.DataBase64))
        {
            var maxBase64Len = ((MaxRawChunkBytes + 2) / 3) * 4;
            if (chunk.DataBase64.Length > maxBase64Len)
            {
                CloseDownloadStream(chunk.TransferId, new InvalidDataException("Relay chunk exceeds maximum allowed size."));
                return false;
            }
        }

        await active.Channel.Writer.WriteAsync(chunk, cancellationToken);
        if (chunk.IsLastChunk)
        {
            active.Channel.Writer.TryComplete();
            _activeDownloads.TryRemove(chunk.TransferId, out _);
        }

        return true;
    }

    public void CloseDownloadStream(Guid transferId, Exception? error = null)
    {
        if (_activeDownloads.TryRemove(transferId, out var active))
        {
            active.Channel.Writer.TryComplete(error);
        }
    }

    private void CancelPendingForDevice(Guid deviceId, string errorCode, string errorMessage)
    {
        foreach (var (corrId, pending) in _pendingRequests)
        {
            if (pending.TargetDeviceId == deviceId && _pendingRequests.TryRemove(corrId, out var removed))
            {
                removed.Completion.TrySetResult(new FileRelayResponseDto
                {
                    CorrelationId = corrId,
                    ResponderDeviceId = deviceId,
                    Success = false,
                    ErrorCode = errorCode,
                    ErrorMessage = errorMessage
                });
            }
        }

        foreach (var (transferId, download) in _activeDownloads)
        {
            if (download.TargetDeviceId == deviceId && _activeDownloads.TryRemove(transferId, out var removed))
            {
                removed.Channel.Writer.TryComplete(new IOException(errorMessage));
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
