using DroidDesk.Windows.Commands;
using DroidDesk.Windows.Contracts;
using DroidDesk.Windows.Files;
using DroidDesk.Windows.Input;
using DroidDesk.Windows.ScreenCapture;
using DroidDesk.Windows.SessionAgent;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddSingleton<IScreenCaptureProvider, WindowsGraphicsCaptureService>();
services.AddSingleton<IInputInjector, WindowsInputInjector>();
services.AddSingleton<SessionBroker>();

using var provider = services.BuildServiceProvider();
var broker = provider.GetRequiredService<SessionBroker>();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var secretDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "DroidDesk", "Secrets");
var secretStore = new DroidDesk.Windows.Core.DpapiSecretStore(secretDir, Microsoft.Extensions.Logging.Abstractions.NullLogger<DroidDesk.Windows.Core.DpapiSecretStore>.Instance);
var identity = new DroidDesk.Windows.Core.WindowsDeviceIdentityService(secretStore, Microsoft.Extensions.Logging.Abstractions.NullLogger<DroidDesk.Windows.Core.WindowsDeviceIdentityService>.Instance);
await identity.InitializeOrLoadPublicKeyAsync();
var localDeviceId = identity.GetDeviceId() ?? Guid.Empty;

var hubUrl = Environment.GetEnvironmentVariable("DROIDDESK_SIGNALING_URL") ?? "https://localhost:56316/api/v1/hubs/control-plane";
var hub = new HubConnectionBuilder()
    .WithUrl(hubUrl, options =>
    {
        if (localDeviceId != Guid.Empty)
        {
            options.HttpMessageHandlerFactory = inner => new DeviceSignedHttpHandler(inner, identity, localDeviceId);
        }
    })
    .WithAutomaticReconnect()
    .Build();

var sharedFilesRoot = Environment.GetEnvironmentVariable("DROIDDESK_SHARED_FILES_ROOT")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DroidDesk", "SharedFiles");
Directory.CreateDirectory(sharedFilesRoot);
var fileService = new SandboxedFileService(
    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["shared_files"] = sharedFilesRoot });
using var fileRelayHandler = localDeviceId != Guid.Empty
    ? new AgentFileRelayHandler(localDeviceId, fileService)
    : null;

var commandExecutor = new AllowlistedCommandExecutor();
using var commandRelayHandler = localDeviceId != Guid.Empty
    ? new AgentCommandRelayHandler(localDeviceId, commandExecutor)
    : null;

var telemetryCollector = new DroidDesk.Windows.Monitoring.WindowsTelemetryCollector();
var telemetryRelayHandler = localDeviceId != Guid.Empty
    ? new AgentTelemetryRelayHandler(localDeviceId, telemetryCollector)
    : null;

var powerExecutor = new WindowsPowerExecutor();
var powerRelayHandler = localDeviceId != Guid.Empty
    ? new AgentPowerRelayHandler(localDeviceId, powerExecutor)
    : null;

hub.On<DroidDesk.Contracts.v1.PowerRelayRequestDto>("ReceivePowerRelayRequest", pwrReq =>
{
    if (powerRelayHandler is null)
    {
        return Task.CompletedTask;
    }

    _ = Task.Run(async () =>
    {
        try
        {
            var response = powerRelayHandler.HandleRequest(pwrReq);
            await hub.InvokeAsync("SubmitPowerRelayResponseAsync", response, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Agent shutting down.
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[PowerAudit] dispatch_error corr={pwrReq.CorrelationId} op={pwrReq.OperationId} err={ex.Message}");
        }
    });

    return Task.CompletedTask;
});

hub.On<DroidDesk.Contracts.v1.TelemetryRelayRequestDto>("ReceiveTelemetryRelayRequest", telReq =>
{
    if (telemetryRelayHandler is null)
    {
        return Task.CompletedTask;
    }

    _ = Task.Run(async () =>
    {
        try
        {
            var response = await telemetryRelayHandler.HandleRequestAsync(telReq, cts.Token);
            await hub.InvokeAsync("SubmitTelemetryRelayResponseAsync", response, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Agent shutting down.
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Telemetry] dispatch_error corr={telReq.CorrelationId} err={ex.Message}");
        }
    });

    return Task.CompletedTask;
});

hub.On<DroidDesk.Contracts.v1.CommandRelayRequestDto>("ReceiveCommandRelayRequest", cmdReq =>
{
    if (commandRelayHandler is null)
    {
        return Task.CompletedTask;
    }

    // Dispatch on the thread pool so incoming cancel requests are not blocked behind a running command.
    _ = Task.Run(async () =>
    {
        try
        {
            var response = await commandRelayHandler.HandleRequestAsync(cmdReq, cts.Token);
            await hub.InvokeAsync("SubmitCommandRelayResponseAsync", response, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Agent shutting down.
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CommandAudit] dispatch_error corr={cmdReq.CorrelationId} cmd={cmdReq.CommandId} err={ex.Message}");
        }
    });

    return Task.CompletedTask;
});

hub.On<DroidDesk.Contracts.v1.FileRelayRequestDto>("ReceiveFileRelayRequest", async relayReq =>
{
    if (fileRelayHandler is null)
    {
        return;
    }

    var response = await fileRelayHandler.HandleRequestAsync(
        relayReq,
        async (chunk, ct) => await hub.InvokeAsync("SubmitFileDownloadChunkAsync", chunk, ct),
        cts.Token);
    await hub.InvokeAsync("SubmitFileRelayResponseAsync", response, cts.Token);
});

hub.Reconnecting += _ =>
{
    fileRelayHandler?.HandleDisconnect();
    commandRelayHandler?.HandleDisconnect();
    return Task.CompletedTask;
};
hub.Closed += _ =>
{
    fileRelayHandler?.HandleDisconnect();
    commandRelayHandler?.HandleDisconnect();
    return Task.CompletedTask;
};
hub.Reconnected += async _ =>
{
    if (localDeviceId != Guid.Empty)
    {
        await hub.InvokeAsync("RegisterDeviceAsync", localDeviceId, cts.Token);
    }
};

DroidDesk.Windows.ScreenCapture.WebRtcMediaSession? activeMedia = null;
DroidDesk.Windows.SessionAgent.RemoteDesktopPipeline? activePipeline = null;
hub.On<Guid, Guid>("SessionRequested", async (sessionId, targetDeviceId) =>
{
    if (targetDeviceId != localDeviceId)
    {
        return;
    }
    Console.WriteLine($"[SessionAgent] SessionRequested session={sessionId} target={targetDeviceId}");
    await hub.InvokeAsync("JoinSessionAsync", sessionId, localDeviceId, cts.Token);
});
hub.On<DroidDesk.Contracts.v1.SignalingMessageDto>("ReceiveSignalingMessage", async msg =>
{
    if (msg.SenderDeviceId == localDeviceId)
    {
        return;
    }
    Console.WriteLine($"[SessionAgent] Signal {msg.MessageType} session={msg.SessionId} len={msg.Payload?.Length ?? 0}");
    if (string.Equals(msg.MessageType, "offer", StringComparison.OrdinalIgnoreCase))
    {
        try
        {
            activePipeline?.Dispose();
            activePipeline = null;
            activeMedia?.Dispose();

            var iceServers = new List<DroidDesk.Contracts.v1.IceServerConfigDto>
            {
                new() { Urls = "stun:stun.l.google.com:19302" }
            };
            var turnUrl = Environment.GetEnvironmentVariable("DROIDDESK_TURN_URL");
            if (!string.IsNullOrWhiteSpace(turnUrl))
            {
                iceServers.Add(new DroidDesk.Contracts.v1.IceServerConfigDto
                {
                    Urls = turnUrl,
                    Username = Environment.GetEnvironmentVariable("DROIDDESK_TURN_USER"),
                    Credential = Environment.GetEnvironmentVariable("DROIDDESK_TURN_PASS")
                });
            }

            Console.WriteLine($"[SessionAgent] Offer has m=video: {msg.Payload?.Contains("m=video") == true}, has VP8: {msg.Payload?.Contains("VP8", StringComparison.OrdinalIgnoreCase) == true}");
            activeMedia = new DroidDesk.Windows.ScreenCapture.WebRtcMediaSession(iceServers);
            activeMedia.OnConnectionStateChanged += st => Console.WriteLine($"[SessionAgent] WebRTC connection state: {st}");
            activeMedia.OnIceCandidateGenerated += async cand =>
            {
                try
                {
                    var candJson = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        candidate = cand.candidate,
                        sdpMid = cand.sdpMid,
                        sdpMLineIndex = cand.sdpMLineIndex
                    });
                    await hub.InvokeAsync("SendSignalingMessageAsync", new DroidDesk.Contracts.v1.SignalingMessageDto
                    {
                        SessionId = msg.SessionId,
                        SenderDeviceId = localDeviceId,
                        MessageType = "ice",
                        Payload = candJson
                    }, cts.Token);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[SessionAgent] ICE send error: {ex.Message}");
                }
            };

            var answer = await activeMedia.AcceptOfferAndCreateAnswerAsync(msg.Payload ?? string.Empty);
            Console.WriteLine($"[SessionAgent] Answer created len={answer.sdp?.Length ?? 0}, has m=video: {answer.sdp?.Contains("m=video") == true}, has VP8: {answer.sdp?.Contains("VP8", StringComparison.OrdinalIgnoreCase) == true}");

            await hub.InvokeAsync("SendSignalingMessageAsync", new DroidDesk.Contracts.v1.SignalingMessageDto
            {
                SessionId = msg.SessionId,
                SenderDeviceId = localDeviceId,
                MessageType = "answer",
                Payload = answer.sdp ?? string.Empty
            }, cts.Token);

            var capture = new DroidDesk.Windows.ScreenCapture.WindowsGraphicsCaptureService();
            var encoder = new DroidDesk.Windows.ScreenCapture.Vp8VideoEncoder();
            var inputInjector = new DroidDesk.Windows.Input.WindowsInputInjector(true);
            activePipeline = new DroidDesk.Windows.SessionAgent.RemoteDesktopPipeline(msg.SessionId, capture, encoder, activeMedia, inputInjector);
            await activePipeline.StartAsync(monitorIndex: 0, cts.Token);
            Console.WriteLine($"[SessionAgent] Pipeline started monitorIndex=0 res={encoder.CurrentConfig.Width}x{encoder.CurrentConfig.Height} isCapturing={capture.IsCapturing} isSupported={capture.IsSupported}");

            var pipeRef = activePipeline;
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested && ReferenceEquals(activePipeline, pipeRef))
                {
                    await Task.Delay(2000, cts.Token);
                    Console.WriteLine($"[SessionAgent] Stats captured={pipeRef.FramesCaptured} transmitted={pipeRef.FramesTransmitted} webrtc={activeMedia?.ConnectionState} inputOk={pipeRef.InputEventsDispatched} inputRej={pipeRef.InputEventsRejected}");
                }
            }, cts.Token);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SessionAgent] Offer handling error: {ex}");
        }
    }
    else if (string.Equals(msg.MessageType, "ice", StringComparison.OrdinalIgnoreCase) && activeMedia is not null)
    {
        var cand = System.Text.Json.JsonSerializer.Deserialize<SIPSorcery.Net.RTCIceCandidateInit>(msg.Payload);
        if (cand is not null)
        {
            activeMedia.AddIceCandidate(cand);
        }
    }
});

_ = Task.Run(async () =>
{
    try
    {
        await hub.StartAsync(cts.Token);
        if (localDeviceId != Guid.Empty)
        {
            await hub.InvokeAsync("RegisterDeviceAsync", localDeviceId, cts.Token);
        }
    }
    catch { }
}, cts.Token);

await broker.RunHeartbeatLoopAsync(cancellationToken: cts.Token);
activeMedia?.Dispose();

file sealed class DeviceSignedHttpHandler : DelegatingHandler
{
    private readonly DroidDesk.Windows.Core.WindowsDeviceIdentityService _identity;
    private readonly Guid _deviceId;

    public DeviceSignedHttpHandler(
        HttpMessageHandler inner,
        DroidDesk.Windows.Core.WindowsDeviceIdentityService identity,
        Guid deviceId) : base(inner)
    {
        _identity = identity;
        _deviceId = deviceId;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var bodyBytes = request.Content is null
            ? Array.Empty<byte>()
            : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        var pathAndQuery = request.RequestUri?.PathAndQuery ?? "/";
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        var nonce = Guid.NewGuid().ToString("N");
        var canonical = DroidDesk.Contracts.v1.AuthHeaders.BuildCanonicalPayload(
            request.Method.Method,
            pathAndQuery,
            timestamp,
            nonce,
            bodyBytes);
        var signature = Convert.ToBase64String(_identity.SignData(canonical));

        request.Headers.Remove(DroidDesk.Contracts.v1.AuthHeaders.DeviceId);
        request.Headers.Remove(DroidDesk.Contracts.v1.AuthHeaders.Timestamp);
        request.Headers.Remove(DroidDesk.Contracts.v1.AuthHeaders.Nonce);
        request.Headers.Remove(DroidDesk.Contracts.v1.AuthHeaders.Signature);

        request.Headers.Add(DroidDesk.Contracts.v1.AuthHeaders.DeviceId, _deviceId.ToString("D"));
        request.Headers.Add(DroidDesk.Contracts.v1.AuthHeaders.Timestamp, timestamp);
        request.Headers.Add(DroidDesk.Contracts.v1.AuthHeaders.Nonce, nonce);
        request.Headers.Add(DroidDesk.Contracts.v1.AuthHeaders.Signature, signature);

        return await base.SendAsync(request, cancellationToken);
    }
}
