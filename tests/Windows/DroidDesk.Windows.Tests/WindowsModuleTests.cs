using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Commands;
using DroidDesk.Windows.Input;
using DroidDesk.Windows.ScreenCapture;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class WindowsModuleTests
{
    [Fact]
    public async Task AllowlistedCommandExecutor_AllowsKnownCommand()
    {
        var executor = new AllowlistedCommandExecutor();
        var result = await executor.ExecuteAsync(new ExecuteCommandRequest
        {
            SessionId = Guid.NewGuid(),
            CommandKey = "system.uptime"
        });

        Assert.Equal(CommandExecutionState.Succeeded, result.State);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task SessionBroker_ReportsInteractiveUnavailableInPhase0()
    {
        var broker = new SessionBroker(new ScreenCaptureStub(), new InputInjectorStub());
        var available = await broker.IsInteractiveSessionAvailableAsync();
        Assert.False(available);
    }
}
