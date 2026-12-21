using DroidDesk.Contracts.v1;
using DroidDesk.Server.Signaling;
using DroidDesk.Windows.Commands;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class CommandCenterRelayTests
{
    private readonly Guid _androidA = Guid.NewGuid();
    private readonly Guid _androidB = Guid.NewGuid();
    private readonly Guid _winA = Guid.NewGuid();
    private readonly Guid _winB = Guid.NewGuid();
    private readonly Guid _sessionA = Guid.NewGuid();

    [Fact]
    public async Task AllowlistedCommandExecutor_RunsRealSafeCommands_AndRejectsUnknownOrInjected()
    {
        var exec = new AllowlistedCommandExecutor();

        var host = await exec.ExecuteAsync(new ExecuteCommandRequest { SessionId = _sessionA, CommandKey = "hostname" });
        Assert.Equal(CommandExecutionState.Succeeded, host.State);
        Assert.Equal(0, host.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(host.StandardOutput));

        var who = await exec.ExecuteAsync(new ExecuteCommandRequest { SessionId = _sessionA, CommandKey = "whoami" });
        Assert.Equal(CommandExecutionState.Succeeded, who.State);
        Assert.False(string.IsNullOrWhiteSpace(who.StandardOutput));

        var procs = await exec.ExecuteAsync(new ExecuteCommandRequest { SessionId = _sessionA, CommandKey = "get_processes" });
        Assert.Equal(CommandExecutionState.Succeeded, procs.State);
        Assert.Contains("NAME", procs.StandardOutput);

        var unknown = await exec.ExecuteAsync(new ExecuteCommandRequest { SessionId = _sessionA, CommandKey = "rm -rf /" });
        Assert.Equal(CommandExecutionState.Rejected, unknown.State);

        var injected = await exec.ExecuteAsync(new ExecuteCommandRequest
        {
            SessionId = _sessionA,
            CommandKey = "hostname",
            Parameters = new Dictionary<string, string> { ["arg"] = "foo; calc.exe" }
        });
        Assert.Equal(CommandExecutionState.Rejected, injected.State);
    }

    [Fact]
    public async Task AgentCommandRelayHandler_EnforcesIsolation_Replay_Expiry_AndCancellation()
    {
        var exec = new AllowlistedCommandExecutor();
        using var handler = new AgentCommandRelayHandler(
            _winA,
            exec,
            (caller, session) => caller == _androidA && session == _sessionA);

        // Wrong target rejected.
        var wrongTarget = await handler.HandleRequestAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-target",
            CommandId = Guid.NewGuid(),
            CallerDeviceId = _androidA,
            TargetDeviceId = _winB,
            SessionId = _sessionA,
            CommandKey = "hostname",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        });
        Assert.False(wrongTarget.Success);
        Assert.Equal("TARGET_MISMATCH", wrongTarget.ErrorCode);

        // Unauthorized caller rejected.
        var unauth = await handler.HandleRequestAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-unauth",
            CommandId = Guid.NewGuid(),
            CallerDeviceId = _androidB,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "hostname",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        });
        Assert.False(unauth.Success);
        Assert.Equal("SESSION_UNAUTHORIZED", unauth.ErrorCode);

        // Replay rejected.
        var req = new CommandRelayRequestDto
        {
            CorrelationId = "c-replay",
            CommandId = Guid.NewGuid(),
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "system.uptime",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        };
        Assert.True((await handler.HandleRequestAsync(req)).Success);
        var replay = await handler.HandleRequestAsync(req);
        Assert.False(replay.Success);
        Assert.Equal("REPLAY_REJECTED", replay.ErrorCode);

        // Cancellation of harmless 10s diagnostic delay.
        var cancelId = Guid.NewGuid();
        var runTask = handler.HandleRequestAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-delay",
            CommandId = cancelId,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "diagnostic.delay",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(20)
        });
        await Task.Delay(250);
        var cancelResp = await handler.HandleRequestAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-cancel",
            CommandId = cancelId,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "cancel",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            IsCancel = true
        });
        Assert.True(cancelResp.Success);
        var finalRun = await runTask;
        Assert.Equal(CommandExecutionState.Cancelled, finalRun.Result!.State);
    }

    [Fact]
    public async Task AgentCommandRelayService_RejectsSpoofedResponse_AndReturnsOfflineWithoutFallback()
    {
        var files = new AgentFileRelayService();
        var cmdRelay = new AgentCommandRelayService(files);

        // Offline -> AGENT_OFFLINE (no local fallback).
        var offline = await cmdRelay.SendCommandAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-off",
            CommandId = Guid.NewGuid(),
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "hostname",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        }, (_, _) => Task.CompletedTask);
        Assert.False(offline.Success);
        Assert.Equal("AGENT_OFFLINE", offline.ErrorCode);

        files.RegisterAgentConnection(_winA, "conn-a");
        var resp = await cmdRelay.SendCommandAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-spoof",
            CommandId = Guid.NewGuid(),
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "hostname",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        }, (_, r) =>
        {
            // Rogue winB tries to spoof winA's response -> rejected!
            Assert.False(cmdRelay.CompleteCommand(_winB, new CommandRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true
            }));
            Assert.True(cmdRelay.CompleteCommand(_winA, new CommandRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true
            }));
            return Task.CompletedTask;
        });
        Assert.True(resp.Success);
    }

    [Fact]
    public async Task AgentCommandRelayService_AsyncLifecycle_EnforcesOwnership_AndDuplicateCancel()
    {
        var files = new AgentFileRelayService();
        files.RegisterAgentConnection(_winA, "conn-a");
        var cmdRelay = new AgentCommandRelayService(files);

        var cmdId = Guid.NewGuid();
        var dispatched = new TaskCompletionSource<CommandRelayRequestDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        var startResp = await cmdRelay.StartCommandAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-async-1",
            CommandId = cmdId,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "diagnostic.delay",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(20)
        }, (_, r) =>
        {
            dispatched.TrySetResult(r);
            return Task.CompletedTask;
        });

        Assert.True(startResp.Success);
        Assert.Equal(CommandExecutionState.Running, startResp.Result!.State);
        Assert.Equal(cmdId, startResp.Result.CommandId);

        await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Duplicate commandId rejected.
        var dupResp = await cmdRelay.StartCommandAsync(new CommandRelayRequestDto
        {
            CorrelationId = "c-async-dup",
            CommandId = cmdId,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            CommandKey = "diagnostic.delay",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(20)
        }, (_, _) => Task.CompletedTask);
        Assert.False(dupResp.Success);
        Assert.Equal("DUPLICATE_COMMAND_ID", dupResp.ErrorCode);

        // Cross-device status read rejected.
        var otherLookup = cmdRelay.GetCommandStatus(_androidB, _winA, cmdId);
        Assert.True(otherLookup.Found);
        Assert.False(otherLookup.Authorized);

        // Owner status read succeeds with Running.
        var ownerLookup = cmdRelay.GetCommandStatus(_androidA, _winA, cmdId);
        Assert.True(ownerLookup.Found);
        Assert.True(ownerLookup.Authorized);
        Assert.Equal(CommandExecutionState.Running, ownerLookup.Status!.State);

        // Cross-device cancel rejected.
        var unauthCancel = cmdRelay.CheckCancelEligibility(_androidB, _winA, cmdId);
        Assert.True(unauthCancel.Found);
        Assert.False(unauthCancel.Authorized);

        // Invalid commandId returns NotFound.
        var missingCancel = cmdRelay.CheckCancelEligibility(_androidA, _winA, Guid.NewGuid());
        Assert.False(missingCancel.Found);

        // Owner cancel allowed once, duplicate cancel rejected.
        var okCancel = cmdRelay.CheckCancelEligibility(_androidA, _winA, cmdId);
        Assert.True(okCancel.Found);
        Assert.True(okCancel.Authorized);
        Assert.False(okCancel.AlreadyCompleted);

        var dupCancel = cmdRelay.CheckCancelEligibility(_androidA, _winA, cmdId);
        Assert.True(dupCancel.AlreadyCompleted);
        Assert.True(dupCancel.AlreadyCancelled);

        cmdRelay.MarkCancelled(cmdId, null);
        var afterCancel = cmdRelay.GetCommandStatus(_androidA, _winA, cmdId);
        Assert.Equal(CommandExecutionState.Cancelled, afterCancel.Status!.State);

        // Clean up pending dispatch TCS so background task exits cleanly.
        cmdRelay.CancelPendingForDevice(_winA);
    }
}
