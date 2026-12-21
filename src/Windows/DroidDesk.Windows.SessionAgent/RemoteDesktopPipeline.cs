using System.Text.Json;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Input;
using DroidDesk.Windows.ScreenCapture;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Orchestrates the interactive remote desktop pipeline:
/// Capture -> H.264 Encoder -> WebRTC Video Track (automatic background frame pump),
/// and WebRTC DataChannel -> WindowsInputInjector.
/// </summary>
public sealed class RemoteDesktopPipeline : IDisposable
{
    private const int MaxInputMessageBytes = 4096;
    private readonly Guid _sessionId;
    private readonly WindowsGraphicsCaptureService _capture;
    private readonly Vp8VideoEncoder _encoder;
    private readonly WebRtcMediaSession _webRtc;
    private readonly WindowsInputInjector _inputInjector;
    private readonly Func<Guid, bool>? _isSessionAuthorized;
    private readonly object _inputLock = new();
    private CancellationTokenSource? _pumpCts;
    private Task? _pumpTask;
    private bool _sessionActive;
    private long _lastSequenceNumber = -1;

    public long FramesCaptured { get; private set; }
    public long FramesTransmitted { get; private set; }
    public long InputEventsDispatched { get; private set; }
    public long InputEventsRejected { get; private set; }

    public RemoteDesktopPipeline(
        Guid sessionId,
        WindowsGraphicsCaptureService capture,
        Vp8VideoEncoder encoder,
        WebRtcMediaSession webRtc,
        WindowsInputInjector inputInjector,
        Func<Guid, bool>? isSessionAuthorized = null)
    {
        _sessionId = sessionId;
        _capture = capture;
        _encoder = encoder;
        _webRtc = webRtc;
        _inputInjector = inputInjector;
        _isSessionAuthorized = isSessionAuthorized;

        _webRtc.OnDataChannelMessage += HandleDataChannelMessage;
        _webRtc.OnDataChannelStateChanged += HandleDataChannelStateChanged;
        _webRtc.OnConnectionStateChanged += HandleConnectionStateChanged;
    }

    public async Task StartAsync(int monitorIndex = 0, CancellationToken cancellationToken = default)
    {
        var cfg = _encoder.CurrentConfig;
        await _capture.StartCaptureAsync(monitorIndex, cfg.Width, cfg.Height, cancellationToken);
        _encoder.Initialize();
        _inputInjector.ActivateSession(_sessionId, cfg.Width, cfg.Height);
        lock (_inputLock)
        {
            _sessionActive = true;
            _lastSequenceNumber = -1;
        }

        _pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _pumpTask = Task.Run(() => RunFramePumpAsync(_pumpCts.Token), _pumpCts.Token);
    }

    private async Task RunFramePumpAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _capture.IsCapturing && _encoder.IsInitialized)
        {
            var frame = _capture.CaptureFrameBgra32();
            if (frame is not null)
            {
                FramesCaptured++;
                var encoded = _encoder.EncodeBgra32Frame(frame);
                if (encoded is not null)
                {
                    uint rtpDuration = (uint)(90000 / Math.Max(1, _encoder.CurrentConfig.TargetFps));
                    _webRtc.SendEncodedVp8Frame(rtpDuration, encoded);
                    FramesTransmitted++;
                }
            }

            var delayMs = Math.Max(16, 1000 / Math.Max(1, _encoder.CurrentConfig.TargetFps));
            try
            {
                await Task.Delay(delayMs, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void PushEncodedFrame(uint durationRtpUnits, byte[] vp8Sample)
    {
        if (!_capture.IsCapturing || !_encoder.IsInitialized)
        {
            return;
        }

        _webRtc.SendEncodedVp8Frame(durationRtpUnits, vp8Sample);
        FramesTransmitted++;
    }

    private void HandleDataChannelStateChanged(bool isOpen)
    {
        if (!isOpen)
        {
            _inputInjector.ReleaseAllPressedInputs();
        }
    }

    private void HandleConnectionStateChanged(SIPSorcery.Net.RTCPeerConnectionState state)
    {
        if (state is SIPSorcery.Net.RTCPeerConnectionState.disconnected
            or SIPSorcery.Net.RTCPeerConnectionState.failed
            or SIPSorcery.Net.RTCPeerConnectionState.closed)
        {
            _inputInjector.ReleaseAllPressedInputs();
        }
    }

    private void HandleDataChannelMessage(string json)
    {
        lock (_inputLock)
        {
            if (!_sessionActive || (_isSessionAuthorized is not null && !_isSessionAuthorized(_sessionId)))
            {
                _inputInjector.ReleaseAllPressedInputs();
                InputEventsRejected++;
                return;
            }

            if (!RemoteInputMessageParser.TryParseAndValidate(
                    json,
                    _sessionId,
                    _inputInjector.DisplayWidth,
                    _inputInjector.DisplayHeight,
                    out var input,
                    out var seq,
                    MaxInputMessageBytes) || input is null)
            {
                InputEventsRejected++;
                return;
            }

            if (seq.HasValue)
            {
                if (seq.Value <= _lastSequenceNumber)
                {
                    InputEventsRejected++;
                    return;
                }
                _lastSequenceNumber = seq.Value;
            }

            try
            {
                _inputInjector.DispatchInputAsync(input).GetAwaiter().GetResult();
                InputEventsDispatched++;
            }
            catch
            {
                InputEventsRejected++;
            }
        }
    }

    public async Task StopAsync()
    {
        lock (_inputLock)
        {
            _sessionActive = false;
        }
        _pumpCts?.Cancel();
        if (_pumpTask is not null)
        {
            try { await _pumpTask; } catch (OperationCanceledException) { }
        }
        _inputInjector.DeactivateSession();
        await _capture.StopCaptureAsync();
        _encoder.Dispose();
    }

    public void Dispose()
    {
        lock (_inputLock)
        {
            _sessionActive = false;
        }
        _webRtc.OnDataChannelMessage -= HandleDataChannelMessage;
        _webRtc.OnDataChannelStateChanged -= HandleDataChannelStateChanged;
        _webRtc.OnConnectionStateChanged -= HandleConnectionStateChanged;
        _pumpCts?.Cancel();
        _pumpCts?.Dispose();
        _inputInjector.DeactivateSession();
        _capture.Dispose();
        _encoder.Dispose();
        _webRtc.Dispose();
    }
}
