using DroidDesk.Contracts.v1;
using DroidDesk.Server.Signaling;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class PowerManagementRelayTests
{
    private readonly Guid _androidA = Guid.NewGuid();
    private readonly Guid _androidB = Guid.NewGuid();
    private readonly Guid _winA = Guid.NewGuid();
    private readonly Guid _winB = Guid.NewGuid();

    [Fact]
    public void WindowsPowerExecutor_EnforcesAllowlist_Confirmation_DelayBounds_AndOwnershipCancel()
    {
        var shutdownCalls = new List<string>();
        var locked = false;
        var slept = false;

        var exec = new WindowsPowerExecutor(
            lockWorkstation: () => { locked = true; return true; },
            requestSleep: () => { slept = true; return true; },
            runShutdownExe: args => { shutdownCalls.Add(args); return (0, string.Empty); });

        // Unknown action rejected.
        var bad = exec.Execute(_winA, Req("format_c", confirmed: true));
        Assert.False(bad.Success);
        Assert.Equal("INVALID_POWER_ACTION", bad.ErrorCode);

        // Unconfirmed shutdown rejected.
        var unconf = exec.Execute(_winA, Req("shutdown", delay: 30, confirmed: false));
        Assert.False(unconf.Success);
        Assert.Equal("CONFIRMATION_REQUIRED", unconf.ErrorCode);

        // Invalid countdown rejected.
        var badDelay = exec.Execute(_winA, Req("restart", delay: 2, confirmed: true));
        Assert.False(badDelay.Success);
        Assert.Equal("INVALID_DELAY", badDelay.ErrorCode);

        // Lock reports ExecutionInitiated (Win32 LockWorkStation does not synchronously verify lock state).
        var lockResp = exec.Execute(_winA, Req("lock", confirmed: true));
        Assert.True(lockResp.Success);
        Assert.True(locked);
        Assert.Equal("ExecutionInitiated", lockResp.Result!.Status);

        // Sleep reports ExecutionInitiated (outcome cannot be verified while host sleeps).
        var sleepResp = exec.Execute(_winA, Req("sleep", confirmed: true));
        Assert.True(sleepResp.Success);
        Assert.True(slept);
        Assert.Equal("ExecutionInitiated", sleepResp.Result!.Status);

        // Cancel without pending returns NO_PENDING_POWER_OP.
        var noPend = exec.Execute(_winA, Req("cancel_shutdown", confirmed: true));
        Assert.False(noPend.Success);
        Assert.Equal("NO_PENDING_POWER_OP", noPend.ErrorCode);

        // Schedule shutdown by androidA.
        var sched = exec.Execute(_winA, Req("shutdown", delay: 45, confirmed: true, caller: _androidA));
        Assert.True(sched.Success);
        Assert.Equal("Scheduled", sched.Result!.Status);
        Assert.Contains("/s /t 45", shutdownCalls[0]);

        // Duplicate schedule rejected while pending.
        var dup = exec.Execute(_winA, Req("restart", delay: 30, confirmed: true, caller: _androidA));
        Assert.False(dup.Success);
        Assert.Equal("ALREADY_SCHEDULED", dup.ErrorCode);

        // Cross-device cancel rejected.
        var unauthCancel = exec.Execute(_winA, Req("cancel_shutdown", confirmed: true, caller: _androidB));
        Assert.False(unauthCancel.Success);
        Assert.Equal("POWER_UNAUTHORIZED", unauthCancel.ErrorCode);

        // Owner cancel succeeds and executes /a.
        var okCancel = exec.Execute(_winA, Req("cancel_shutdown", confirmed: true, caller: _androidA));
        Assert.True(okCancel.Success);
        Assert.Equal("Cancelled", okCancel.Result!.Status);
        Assert.Contains("/a", shutdownCalls[^1]);

        // Duplicate cancel returns NO_PENDING_POWER_OP and does NOT invoke shutdown.exe /a again.
        var callCountBefore = shutdownCalls.Count;
        var dupCancel = exec.Execute(_winA, Req("cancel_shutdown", confirmed: true, caller: _androidA));
        Assert.False(dupCancel.Success);
        Assert.Equal("NO_PENDING_POWER_OP", dupCancel.ErrorCode);
        Assert.Equal(callCountBefore, shutdownCalls.Count);
    }

    [Fact]
    public void WindowsPowerExecutor_CancelRejectsWrongOperationId_AndRefusesAfterAgentRestart()
    {
        var shutdownCalls = new List<string>();
        var exec = new WindowsPowerExecutor(runShutdownExe: args => { shutdownCalls.Add(args); return (0, string.Empty); });

        var sched = exec.Execute(_winA, Req("shutdown", delay: 30, confirmed: true, caller: _androidA));
        Assert.True(sched.Success);

        // Wrong TargetOperationId rejected without invoking /a.
        var wrongOp = exec.Execute(_winA, new PowerRelayRequestDto
        {
            CorrelationId = "c-wrong-op",
            OperationId = Guid.NewGuid(),
            TargetOperationId = Guid.NewGuid(),
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            Action = "cancel_shutdown",
            Confirmed = true,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(15)
        });
        Assert.False(wrongOp.Success);
        Assert.Equal("OPERATION_MISMATCH", wrongOp.ErrorCode);
        Assert.Single(shutdownCalls);

        // Simulated Agent restart (fresh executor with empty in-memory state) refuses to blindly abort OS shutdown.
        var restartedExec = new WindowsPowerExecutor(runShutdownExe: args => { shutdownCalls.Add(args); return (0, string.Empty); });
        var afterRestart = restartedExec.Execute(_winA, Req("cancel_shutdown", confirmed: true, caller: _androidA));
        Assert.False(afterRestart.Success);
        Assert.Equal("NO_PENDING_POWER_OP", afterRestart.ErrorCode);
        Assert.Single(shutdownCalls);
    }

    [Fact]
    public void AgentPowerRelayHandler_RejectsMismatch_Expiry_AndReplay()
    {
        var exec = new WindowsPowerExecutor(lockWorkstation: () => true);
        var handler = new AgentPowerRelayHandler(_winA, exec);

        var mismatch = handler.HandleRequest(Req("lock", target: _winB, corr: "p-mismatch"));
        Assert.False(mismatch.Success);
        Assert.Equal("TARGET_MISMATCH", mismatch.ErrorCode);

        var expired = handler.HandleRequest(new PowerRelayRequestDto
        {
            CorrelationId = "p-exp",
            OperationId = Guid.NewGuid(),
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            Action = "lock",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1)
        });
        Assert.False(expired.Success);
        Assert.Equal("REQUEST_EXPIRED", expired.ErrorCode);

        var okReq = Req("lock", corr: "p-ok");
        Assert.True(handler.HandleRequest(okReq).Success);
        var replay = handler.HandleRequest(okReq);
        Assert.False(replay.Success);
        Assert.Equal("REPLAY_REJECTED", replay.ErrorCode);
    }

    [Fact]
    public async Task AgentPowerRelayService_ReturnsOfflineWithoutFallback_AndRejectsSpoofedResponder()
    {
        var files = new AgentFileRelayService();
        var power = new AgentPowerRelayService(files);

        var offline = await power.SendPowerAsync(Req("lock", corr: "pr-off"), (_, _) => Task.CompletedTask);
        Assert.False(offline.Success);
        Assert.Equal("AGENT_OFFLINE", offline.ErrorCode);

        files.RegisterAgentConnection(_winA, "conn-a");
        var resp = await power.SendPowerAsync(Req("lock", corr: "pr-spoof"), (_, r) =>
        {
            Assert.False(power.CompletePower(_winB, new PowerRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true
            }));
            Assert.True(power.CompletePower(_winA, new PowerRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true
            }));
            return Task.CompletedTask;
        });
        Assert.True(resp.Success);
    }

    private PowerRelayRequestDto Req(
        string action,
        int delay = 30,
        bool confirmed = false,
        Guid? caller = null,
        Guid? target = null,
        string? corr = null) => new()
    {
        CorrelationId = corr ?? Guid.NewGuid().ToString("N"),
        OperationId = Guid.NewGuid(),
        CallerDeviceId = caller ?? _androidA,
        TargetDeviceId = target ?? _winA,
        Action = action,
        DelaySeconds = delay,
        Confirmed = confirmed,
        ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(15)
    };
}
