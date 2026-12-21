using Xunit;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Input;
using DroidDesk.Windows.SessionAgent;

namespace DroidDesk.Windows.Tests;

public class RemoteInputPipelineTests
{
    private static readonly Guid ValidSessionId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Fact]
    public void TryParseAndValidate_MapsAllSupportedTypesAndNormalizedCoords()
    {
        const int width = 1920;
        const int height = 1080;

        var clickJson = $$"""{"sessionId":"{{ValidSessionId}}","type":"mouse_click","x":0.5,"y":0.5,"button":"right"}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(clickJson, ValidSessionId, width, height, out var clickDto));
        Assert.Equal(RemoteInputType.RightClick, clickDto!.InputType);
        Assert.Equal(960, clickDto.X);
        Assert.Equal(540, clickDto.Y);

        var downJson = $$"""{"sessionId":"{{ValidSessionId}}","type":"mouse_down","x":0.0,"y":1.0,"button":"left"}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(downJson, ValidSessionId, width, height, out var downDto));
        Assert.Equal(RemoteInputType.LeftDown, downDto!.InputType);
        Assert.Equal(0, downDto.X);
        Assert.Equal(1079, downDto.Y);

        var upJson = $$"""{"sessionId":"{{ValidSessionId}}","type":"mouse_up","x":1.0,"y":0.0,"button":"left"}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(upJson, ValidSessionId, width, height, out var upDto));
        Assert.Equal(RemoteInputType.LeftUp, upDto!.InputType);
        Assert.Equal(1919, upDto.X);
        Assert.Equal(0, upDto.Y);

        var scrollJson = $$"""{"sessionId":"{{ValidSessionId}}","type":"scroll","x":0.5,"y":0.5,"deltaY":-120}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(scrollJson, ValidSessionId, width, height, out var scrollDto));
        Assert.Equal(RemoteInputType.Scroll, scrollDto!.InputType);
        Assert.Equal(-120, scrollDto.ScrollDelta);

        var keyDownJson = $$"""{"sessionId":"{{ValidSessionId}}","type":"key","keyCode":27,"isDown":true}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(keyDownJson, ValidSessionId, width, height, out var keyDownDto));
        Assert.Equal(RemoteInputType.KeyDown, keyDownDto!.InputType);
        Assert.Equal(27, keyDownDto.VirtualKeyCode);

        var keyUpJson = $$"""{"sessionId":"{{ValidSessionId}}","type":"key","keyCode":27,"isDown":false}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(keyUpJson, ValidSessionId, width, height, out var keyUpDto));
        Assert.Equal(RemoteInputType.KeyUp, keyUpDto!.InputType);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("""{"type":"mouse_click","x":0.5,"y":0.5,"button":"left"}""")] // missing sessionId
    [InlineData("""{"sessionId":"99999999-9999-9999-9999-999999999999","type":"mouse_click","x":0.5,"y":0.5,"button":"left"}""")] // wrong sessionId
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"unknown_event","x":0.5,"y":0.5}""")] // unsupported type
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"mouse_move","x":-0.1,"y":0.5}""")] // negative coord
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"mouse_move","x":0.5,"y":1.2}""")] // >1 coord
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"key","keyCode":0,"isDown":true}""")] // invalid keyCode
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"key","keyCode":256,"isDown":true}""")] // >255 keyCode
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"scroll","x":0.5,"y":0.5,"deltaY":0}""")] // zero scroll
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"scroll","x":0.5,"y":0.5,"deltaY":1201}""")] // >1200 scroll
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"key","keyCode":255,"isDown":true}""")] // >254 keyCode
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"mouse_down","x":0.5,"y":0.5,"button":"right"}""")] // right mouse_down disallowed
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"mouse_move","x":0.5,"y":0.5,"extra":"bad"}""")] // unknown property
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"mouse_move","x":0.5,"x":0.6,"y":0.5}""")] // duplicate key
    [InlineData("""{"sessionId":"11111111-2222-3333-4444-555555555555","type":"mouse_move","x":0.5,"y":0.5,"seq":-1}""")] // negative seq
    public void TryParseAndValidate_RejectsMalformedUnauthorizedAndInvalidInputs(string json)
    {
        Assert.False(RemoteInputMessageParser.TryParseAndValidate(json, ValidSessionId, 1280, 720, out var dto));
        Assert.Null(dto);
    }

    [Fact]
    public void TryParseAndValidate_RejectsOversizedPayload()
    {
        var padding = new string('a', 5000);
        var oversized = $$"""{"sessionId":"{{ValidSessionId}}","type":"mouse_move","x":0.5,"y":0.5,"pad":"{{padding}}"}""";
        Assert.False(RemoteInputMessageParser.TryParseAndValidate(oversized, ValidSessionId, 1280, 720, out _));
    }

    [Fact]
    public async Task WindowsInputInjector_EnforcesSessionAuthorizationAndBounds()
    {
        var injector = new WindowsInputInjector(enableNativeSendInput: false);

        // No active session -> UnauthorizedAccessException
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto
            {
                SessionId = ValidSessionId,
                InputType = RemoteInputType.LeftDown,
                X = 100,
                Y = 100
            }));

        injector.ActivateSession(ValidSessionId, 1280, 720);

        // Out of bounds -> ArgumentOutOfRangeException
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto
            {
                SessionId = ValidSessionId,
                InputType = RemoteInputType.MouseMove,
                X = 1280,
                Y = 100
            }));

        // Valid LeftDown, MouseMove, LeftUp, KeyDown, KeyUp
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.LeftDown, X = 100, Y = 100 });
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.MouseMove, X = 200, Y = 200 });
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.LeftUp, X = 200, Y = 200 });
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.KeyDown, VirtualKeyCode = 0x1B });
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.KeyUp, VirtualKeyCode = 0x1B });

        injector.DeactivateSession();
        Assert.False(injector.HasActiveSession);
    }

    [Fact]
    public async Task WindowsInputInjector_ReleasesStuckInputsOnDisconnectOrSessionReplacement()
    {
        var sessionA = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var sessionB = Guid.Parse("22222222-3333-4444-4444-555555555555");
        var injector = new WindowsInputInjector(enableNativeSendInput: false);

        injector.ActivateSession(sessionA, 1280, 720);
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = sessionA, InputType = RemoteInputType.LeftDown, X = 100, Y = 100 });
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = sessionA, InputType = RemoteInputType.KeyDown, VirtualKeyCode = 0x11 }); // Ctrl
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = sessionA, InputType = RemoteInputType.KeyDown, VirtualKeyCode = 0x41 }); // A

        Assert.True(injector.IsLeftButtonDown);
        Assert.Equal(2, injector.PressedKeyCount);

        // Replacing sessionA with sessionB must release stuck mouse + keys
        injector.ActivateSession(sessionB, 1280, 720);
        Assert.False(injector.IsLeftButtonDown);
        Assert.Equal(0, injector.PressedKeyCount);
        Assert.Equal(3, injector.TotalReleasedOnCleanup);

        // Cross-session input from sessionA is rejected
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = sessionA, InputType = RemoteInputType.MouseMove, X = 50, Y = 50 }));

        // Revoking sessionB clears stuck inputs and blocks reactivation
        await injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = sessionB, InputType = RemoteInputType.LeftDown, X = 50, Y = 50 });
        injector.RevokeSession(sessionB);
        Assert.False(injector.HasActiveSession);
        Assert.False(injector.IsLeftButtonDown);
        Assert.True(injector.IsSessionRevoked(sessionB));
        Assert.Throws<UnauthorizedAccessException>(() => injector.ActivateSession(sessionB, 1280, 720));
    }

    [Fact]
    public async Task WindowsInputInjector_RejectsInvalidKeyScrollAndEnumValues()
    {
        var injector = new WindowsInputInjector(enableNativeSendInput: false);
        injector.ActivateSession(ValidSessionId, 1280, 720);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.KeyDown, VirtualKeyCode = 255 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = RemoteInputType.Scroll, ScrollDelta = 0, X = 10, Y = 10 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            injector.DispatchInputAsync(new RemoteInputEventDto { SessionId = ValidSessionId, InputType = (RemoteInputType)999, X = 10, Y = 10 }));
    }

    [Fact]
    public void TryParseAndValidate_ParsesOptionalSequenceNumber()
    {
        var json = $$"""{"sessionId":"{{ValidSessionId}}","type":"mouse_move","x":0.5,"y":0.5,"seq":42}""";
        Assert.True(RemoteInputMessageParser.TryParseAndValidate(json, ValidSessionId, 1280, 720, out var dto, out var seq));
        Assert.NotNull(dto);
        Assert.Equal(42L, seq);
    }
}
