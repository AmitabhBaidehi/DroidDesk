using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Input;
using DroidDesk.Windows.ScreenCapture;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class Phase2MediaAndInputTests
{
    [Fact]
    public async Task WindowsGraphicsCaptureService_TracksCaptureAndResolutionChanges()
    {
        using var capture = new WindowsGraphicsCaptureService();
        Assert.False(capture.IsCapturing);

        await capture.StartCaptureAsync(0, 1280, 720);
        Assert.True(capture.IsCapturing);
        Assert.Equal((1280, 720), capture.CurrentResolution);

        capture.OnDisplayResolutionChanged(1920, 1080);
        Assert.Equal((1920, 1080), capture.CurrentResolution);

        await capture.StopCaptureAsync();
        Assert.False(capture.IsCapturing);
    }

    [Fact]
    public void Vp8VideoEncoder_Initializes720pAndAdaptsBitrate()
    {
        using var encoder = new Vp8VideoEncoder();
        encoder.Initialize();
        Assert.True(encoder.IsInitialized);
        Assert.Equal(1280, encoder.CurrentConfig.Width);
        Assert.Equal(720, encoder.CurrentConfig.Height);

        encoder.UpdateAdaptiveSettings(15, 1_200_000);
        Assert.Equal(15, encoder.CurrentConfig.TargetFps);
        Assert.Equal(1_200_000, encoder.CurrentConfig.TargetBitrateBps);

        var bgra = new byte[1280 * 720 * 4];
        // Fill with a non-zero test pattern
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = 0x20;     // B
            bgra[i + 1] = 0x80; // G
            bgra[i + 2] = 0x40; // R
            bgra[i + 3] = 0xFF; // A
        }

        var encoded = encoder.EncodeBgra32Frame(bgra);
        Assert.NotNull(encoded);
        Assert.NotEmpty(encoded);

        using var decoder = new SIPSorceryMedia.Encoders.VpxVideoEncoder();
        var decoded = decoder.DecodeVideo(encoded, SIPSorceryMedia.Abstractions.VideoPixelFormatsEnum.I420, SIPSorceryMedia.Abstractions.VideoCodecsEnum.VP8);
        Assert.NotNull(decoded);
        Assert.NotEmpty(decoded);
    }

    [Fact]
    public async Task WindowsInputInjector_RejectsUnauthorizedAndOutOfBoundsInput()
    {
        var injector = new WindowsInputInjector();
        var sessionId = Guid.NewGuid();

        // No active session -> rejected
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto
            {
                SessionId = sessionId,
                InputType = RemoteInputType.LeftClick,
                X = 100,
                Y = 100
            }));

        injector.ActivateSession(sessionId, 1280, 720);

        // Out of bounds -> rejected
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto
            {
                SessionId = sessionId,
                InputType = RemoteInputType.MouseMove,
                X = 1500,
                Y = 100
            }));

        // Valid input -> accepted
        await injector.DispatchInputAsync(new RemoteInputEventDto
        {
            SessionId = sessionId,
            InputType = RemoteInputType.LeftClick,
            X = 640,
            Y = 360
        });
    }

    [Fact]
    public async Task WebRtcMediaSession_NegotiatesSdpOfferAndAnswer()
    {
        var iceServers = new List<IceServerConfigDto>
        {
            new() { Urls = "stun:stun.l.google.com:19302" }
        };

        using var offerer = new WebRtcMediaSession(iceServers);
        using var answerer = new WebRtcMediaSession(iceServers);

        var offer = await offerer.CreateOfferAsync();
        Assert.False(string.IsNullOrWhiteSpace(offer.sdp));
        Assert.Contains("VP8", offer.sdp);

        var answer = await answerer.AcceptOfferAndCreateAnswerAsync(offer.sdp);
        Assert.False(string.IsNullOrWhiteSpace(answer.sdp));

        offerer.SetRemoteAnswer(answer.sdp);
    }

    [Fact]
    public async Task RemoteDesktopPipeline_StartsCapturesEncodesAndStopsCleanly()
    {
        var sessionId = Guid.NewGuid();
        var iceServers = new List<IceServerConfigDto> { new() { Urls = "stun:stun.l.google.com:19302" } };
        using var capture = new WindowsGraphicsCaptureService();
        using var encoder = new Vp8VideoEncoder();
        using var webRtc = new WebRtcMediaSession(iceServers);
        var injector = new WindowsInputInjector(enableNativeSendInput: false);

        using var pipeline = new RemoteDesktopPipeline(sessionId, capture, encoder, webRtc, injector);
        await pipeline.StartAsync(0);

        Assert.True(capture.IsCapturing);
        Assert.True(encoder.IsInitialized);
        Assert.True(injector.HasActiveSession);

        pipeline.PushEncodedFrame(3000, new byte[] { 0x00, 0x00, 0x00, 0x01, 0x65 });
        Assert.Equal(1, pipeline.FramesTransmitted);

        await pipeline.StopAsync();
        Assert.False(capture.IsCapturing);
        Assert.False(encoder.IsInitialized);
        Assert.False(injector.HasActiveSession);
    }
}
