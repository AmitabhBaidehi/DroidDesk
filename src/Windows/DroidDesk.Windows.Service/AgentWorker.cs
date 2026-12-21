using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Contracts;
using DroidDesk.Windows.Core;

namespace DroidDesk.Windows.Service;

/// <summary>
/// Background worker for the DroidDesk Windows Agent.
/// Initializes device identity, registers with the Control Plane, and sends periodic heartbeats.
/// </summary>
public sealed class AgentWorker : BackgroundService
{
    private readonly ILogger<AgentWorker> _logger;
    private readonly ISessionBroker _sessionBroker;
    private readonly ISystemMonitor _systemMonitor;
    private readonly WindowsDeviceIdentityService _identityService;
    private readonly BackendCommunicationService _backend;
    private DateTimeOffset? _lastAgentHeartbeatUtc;

    public bool IsAgentHealthy =>
        _lastAgentHeartbeatUtc.HasValue && (DateTimeOffset.UtcNow - _lastAgentHeartbeatUtc.Value) < TimeSpan.FromSeconds(45);

    public AgentWorker(
        ILogger<AgentWorker> logger,
        ISessionBroker sessionBroker,
        ISystemMonitor systemMonitor,
        WindowsDeviceIdentityService identityService,
        BackendCommunicationService backend)
    {
        _logger = logger;
        _sessionBroker = sessionBroker;
        _systemMonitor = systemMonitor;
        _identityService = identityService;
        _backend = backend;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interactiveAvailable = await _sessionBroker.IsInteractiveSessionAvailableAsync(stoppingToken);
        var publicKey = await _identityService.InitializeOrLoadPublicKeyAsync(stoppingToken);

        _ = Task.Run(() => RunIpcListenerAsync(stoppingToken), stoppingToken);

        _logger.LogInformation(
            "DroidDesk Windows Agent started (Phase 1). Interactive session available: {InteractiveAvailable}",
            interactiveAvailable);

        if (_identityService.GetDeviceId() is null)
        {
            try
            {
                var reg = await _backend.RegisterAsync(new RegisterDeviceRequest
                {
                    DeviceName = Environment.MachineName,
                    Role = DeviceRole.WindowsAgent,
                    PublicKeyBase64 = publicKey,
                    PlatformInfo = Environment.OSVersion.VersionString
                }, stoppingToken);

                await _identityService.SetDeviceIdAsync(reg.DeviceId, stoppingToken);
                _logger.LogInformation("Registered Windows Agent with DeviceId {DeviceId}", reg.DeviceId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Initial registration failed; will retry on next cycle.");
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            if (_identityService.GetDeviceId() is not null)
            {
                try
                {
                    var summary = await _systemMonitor.GetSystemSummaryAsync(stoppingToken);
                    await _backend.SendHeartbeatAsync(new DeviceHeartbeatRequest
                    {
                        Hostname = Environment.MachineName,
                        WindowsVersion = Environment.OSVersion.VersionString,
                        AgentVersion = "0.1.0",
                        SystemSummary = summary
                    }, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Heartbeat submission failed.");
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    private async Task RunIpcListenerAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SecureNamedPipeIpc.RunBidirectionalServerOnceAsync(
                    SecureNamedPipeIpc.PipeName,
                    HandleIpcEnvelope,
                    stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Named Pipe IPC listener error; restarting listener.");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    private IpcMessageEnvelope HandleIpcEnvelope(IpcMessageEnvelope req)
    {
        return req.MessageType switch
        {
            IpcMessageType.GetStatus => new IpcMessageEnvelope(
                "1.0",
                req.RequestId,
                req.CorrelationId,
                IpcMessageType.StatusResponse,
                SecureNamedPipeIpc.SerializeStatus(new IpcStatusSnapshot(
                    "Running",
                    _identityService.GetDeviceId() is not null,
                    _identityService.GetDeviceId()?.ToString("D"),
                    IsAgentHealthy,
                    DateTimeOffset.UtcNow))),
            IpcMessageType.AgentConnected or IpcMessageType.AgentHeartbeat or IpcMessageType.AgentHealthSnapshot =>
                RecordAgentHeartbeat(req),
            IpcMessageType.SessionStateChanged =>
                req with { MessageType = IpcMessageType.Ack },
            _ => req with { MessageType = IpcMessageType.Rejected }
        };
    }

    private IpcMessageEnvelope RecordAgentHeartbeat(IpcMessageEnvelope req)
    {
        _lastAgentHeartbeatUtc = DateTimeOffset.UtcNow;
        return req with { MessageType = IpcMessageType.Ack };
    }
}
