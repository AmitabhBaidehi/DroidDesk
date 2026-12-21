using DroidDesk.Contracts.v1;
using DroidDesk.Server.Contracts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDesk.Server.Signaling;

/// <summary>
/// Control-plane SignalR hub for session signaling and device presence.
/// Enforces authoritative session ownership on every join and signaling relay.
/// </summary>
public sealed class ControlPlaneHub : Hub
{
    private readonly ILogger<ControlPlaneHub> _logger;
    private readonly ISessionAuthorizationService _sessionAuth;
    private readonly IAuditLogger _audit;
    private readonly AgentFileRelayService _relay;
    private readonly AgentCommandRelayService _commandRelay;
    private readonly AgentTelemetryRelayService? _telemetryRelay;
    private readonly AgentPowerRelayService? _powerRelay;

    public ControlPlaneHub(
        ILogger<ControlPlaneHub> logger,
        ISessionAuthorizationService sessionAuth,
        IAuditLogger audit,
        AgentFileRelayService relay,
        AgentCommandRelayService commandRelay,
        AgentTelemetryRelayService? telemetryRelay = null,
        AgentPowerRelayService? powerRelay = null)
    {
        _logger = logger;
        _sessionAuth = sessionAuth;
        _audit = audit;
        _relay = relay;
        _commandRelay = commandRelay;
        _telemetryRelay = telemetryRelay;
        _powerRelay = powerRelay;
    }

    public async Task SendSignalingMessageAsync(SignalingMessageDto message)
    {
        if (!await _sessionAuth.IsDeviceAuthorizedForSessionAsync(message.SenderDeviceId, message.SessionId))
        {
            await _audit.LogEventAsync("signaling.access_denied", message.SenderDeviceId, message.SessionId.ToString("N"),
                "Rejected unauthorized signaling message", Context.ConnectionAborted);
            throw new HubException("Unauthorized: device is not an active participant of this session.");
        }

        _logger.LogInformation(
            "Relaying signaling message {MessageType} for session {SessionId} from device {SenderDeviceId}",
            message.MessageType,
            message.SessionId,
            message.SenderDeviceId);

        await Clients.Group(message.SessionId.ToString())
            .SendAsync("ReceiveSignalingMessage", message);
    }

    public async Task JoinSessionAsync(Guid sessionId, Guid deviceId)
    {
        if (!await _sessionAuth.IsDeviceAuthorizedForSessionAsync(deviceId, sessionId))
        {
            await _audit.LogEventAsync("signaling.join_denied", deviceId, sessionId.ToString("N"),
                "Rejected unauthorized session join", Context.ConnectionAborted);
            throw new HubException("Unauthorized: device cannot join this session.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, sessionId.ToString());
    }

    public async Task RegisterDeviceAsync(Guid deviceId)
    {
        if (deviceId == Guid.Empty)
        {
            throw new HubException("Invalid device identity.");
        }
        var authDeviceId = ResolveAuthenticatedDeviceId();
        if (authDeviceId == Guid.Empty)
        {
            await _audit.LogEventAsync("signaling.register_denied", null, deviceId.ToString("N"),
                "Rejected unauthenticated device registration", Context.ConnectionAborted);
            throw new HubException("Unauthorized: authenticated device identity is required.");
        }
        if (authDeviceId != deviceId)
        {
            await _audit.LogEventAsync("signaling.register_denied", authDeviceId, deviceId.ToString("N"),
                "Rejected spoofed device registration", Context.ConnectionAborted);
            throw new HubException("Unauthorized: cannot register another device's identity.");
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, $"device:{authDeviceId:D}");
        _relay.RegisterAgentConnection(authDeviceId, Context.ConnectionId);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        var devId = ResolveAuthenticatedDeviceId();
        _relay.UnregisterConnection(Context.ConnectionId);
        if (devId != Guid.Empty && !_relay.IsAgentConnected(devId))
        {
            _commandRelay.CancelPendingForDevice(devId);
            _telemetryRelay?.CancelPendingForDevice(devId);
            _powerRelay?.CancelPendingForDevice(devId);
        }
        return base.OnDisconnectedAsync(exception);
    }

    public Task SubmitPowerRelayResponseAsync(PowerRelayResponseDto response)
    {
        var senderId = ResolveAuthenticatedDeviceId();
        if (senderId == Guid.Empty || _powerRelay is null || !_powerRelay.CompletePower(senderId, response))
        {
            throw new HubException("Unauthorized or unrecognized power relay response.");
        }
        return Task.CompletedTask;
    }

    public Task SubmitTelemetryRelayResponseAsync(TelemetryRelayResponseDto response)
    {
        var senderId = ResolveAuthenticatedDeviceId();
        if (senderId == Guid.Empty || _telemetryRelay is null || !_telemetryRelay.CompleteTelemetry(senderId, response))
        {
            throw new HubException("Unauthorized or unrecognized telemetry relay response.");
        }
        return Task.CompletedTask;
    }

    public Task SubmitCommandRelayResponseAsync(CommandRelayResponseDto response)
    {
        var senderId = ResolveAuthenticatedDeviceId();
        if (senderId == Guid.Empty || !_commandRelay.CompleteCommand(senderId, response))
        {
            throw new HubException("Unauthorized or unrecognized command relay response.");
        }
        return Task.CompletedTask;
    }

    public Task SubmitFileRelayResponseAsync(FileRelayResponseDto response)
    {
        var senderId = ResolveAuthenticatedDeviceId();
        if (senderId == Guid.Empty || !_relay.CompleteRequest(senderId, response))
        {
            throw new HubException("Unauthorized or unrecognized file relay response.");
        }
        return Task.CompletedTask;
    }

    public async Task SubmitFileDownloadChunkAsync(FileRelayChunkDto chunk)
    {
        var senderId = ResolveAuthenticatedDeviceId();
        if (senderId == Guid.Empty || !await _relay.DeliverDownloadChunkAsync(senderId, chunk, Context.ConnectionAborted))
        {
            throw new HubException("Unauthorized or unrecognized file download chunk.");
        }
    }

    private Guid ResolveAuthenticatedDeviceId()
    {
        var httpContext = Context.GetHttpContext();
        if (httpContext?.Items.TryGetValue("AuthenticatedDeviceId", out var authObj) == true &&
            authObj is Guid authDeviceId &&
            authDeviceId != Guid.Empty)
        {
            return authDeviceId;
        }

        return Guid.Empty;
    }
}
