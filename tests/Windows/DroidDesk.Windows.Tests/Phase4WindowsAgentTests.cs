using DroidDesk.Windows.Core;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class Phase4WindowsAgentTests
{
    [Fact]
    public void WindowsSessionSupervisor_PreventsDuplicateSessionAgent()
    {
        var supervisor = new WindowsSessionSupervisor();
        Assert.True(supervisor.TryMarkAgentStarted());
        Assert.False(supervisor.TryMarkAgentStarted());

        supervisor.MarkAgentStopped();
        Assert.True(supervisor.TryMarkAgentStarted());
    }

    [Fact]
    public void SecureNamedPipeIpc_RoundtripsStatusAndCreatesRestrictedAcl()
    {
        var snapshot = new IpcStatusSnapshot("Running", true, "dev-123", false, DateTimeOffset.UtcNow);
        var json = SecureNamedPipeIpc.SerializeStatus(snapshot);
        var parsed = SecureNamedPipeIpc.DeserializeStatus(json);

        Assert.NotNull(parsed);
        Assert.Equal("Running", parsed.ServiceStatus);
        Assert.True(parsed.IsRegistered);

        if (OperatingSystem.IsWindows())
        {
            var acl = SecureNamedPipeIpc.CreateRestrictedPipeSecurity();
            Assert.NotNull(acl);
        }
    }

    [Fact]
    public async Task SecureNamedPipeIpc_ServerAndClientRoundtripOverNamedPipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var pipeName = $"DroidDesk.Test.Ipc.{Guid.NewGuid():N}";
        var expected = new IpcStatusSnapshot("Running", true, "win-001", true, DateTimeOffset.UtcNow);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var serverTask = SecureNamedPipeIpc.RunServerOnceAsync(pipeName, () => expected, cts.Token);
        var actual = await SecureNamedPipeIpc.QueryStatusAsync(pipeName, timeoutMs: 3000, cts.Token);
        await serverTask;

        Assert.NotNull(actual);
        Assert.Equal("Running", actual.ServiceStatus);
        Assert.Equal("win-001", actual.DeviceId);
        Assert.True(actual.HasActiveRemoteSession);
    }

    [Fact]
    public async Task SecureNamedPipeIpc_RejectsOversizedMessage()
    {
        using var ms = new MemoryStream();
        var oversized = new string('A', SecureNamedPipeIpc.MaxMessageBytes + 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SecureNamedPipeIpc.WriteFramedMessageAsync(ms, oversized));
    }

    [Fact]
    public void WindowsSessionSupervisor_TracksLogonLockUnlockAndLogoff()
    {
        var supervisor = new WindowsSessionSupervisor();
        supervisor.OnSessionEvent(WtsSessionEvent.Logon, 1);
        Assert.Equal(1u, supervisor.ActiveConsoleSessionId);
        Assert.False(supervisor.IsSessionLocked);

        supervisor.OnSessionEvent(WtsSessionEvent.Lock, 1);
        Assert.True(supervisor.IsSessionLocked);

        supervisor.OnSessionEvent(WtsSessionEvent.Unlock, 1);
        Assert.False(supervisor.IsSessionLocked);

        supervisor.OnSessionEvent(WtsSessionEvent.Logoff, 1);
        Assert.Null(supervisor.ActiveConsoleSessionId);
        Assert.False(supervisor.IsSessionAgentRunning);
    }

    [Fact]
    public async Task SessionBroker_QueriesServiceStatusWithRetry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var pipeName = $"DroidDesk.Test.Broker.{Guid.NewGuid():N}";
        var expected = new IpcStatusSnapshot("Running", true, "win-broker-01", false, DateTimeOffset.UtcNow);
        var serverTask = SecureNamedPipeIpc.RunServerOnceAsync(pipeName, () => expected);

        var broker = new SessionBroker(new DroidDesk.Windows.ScreenCapture.WindowsGraphicsCaptureService(), new DroidDesk.Windows.Input.WindowsInputInjector(false));
        var actual = await broker.QueryServiceStatusWithRetryAsync(pipeName);
        await serverTask;

        Assert.NotNull(actual);
        Assert.Equal("win-broker-01", actual.DeviceId);
    }

    [Fact]
    public async Task BidirectionalIpc_HandlesAgentHeartbeatAndRejectsInvalidVersion()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var pipeName = $"DroidDesk.Test.Bidi.{Guid.NewGuid():N}";
        var serverTask = SecureNamedPipeIpc.RunBidirectionalServerOnceAsync(pipeName, req =>
            req.MessageType == IpcMessageType.AgentHeartbeat
                ? req with { MessageType = IpcMessageType.Ack }
                : req with { MessageType = IpcMessageType.Rejected });

        var broker = new SessionBroker(new DroidDesk.Windows.ScreenCapture.WindowsGraphicsCaptureService(), new DroidDesk.Windows.Input.WindowsInputInjector(false));
        var ack = await broker.SendAgentHeartbeatAsync(pipeName);
        await serverTask;

        Assert.NotNull(ack);
        Assert.Equal(IpcMessageType.Ack, ack.MessageType);

        // Invalid version -> Rejected
        var pipeName2 = $"DroidDesk.Test.Bidi2.{Guid.NewGuid():N}";
        var serverTask2 = SecureNamedPipeIpc.RunBidirectionalServerOnceAsync(pipeName2, req => req with { MessageType = IpcMessageType.Ack });
        var rejected = await SecureNamedPipeIpc.SendEnvelopeAsync(pipeName2, new IpcMessageEnvelope("9.9", "r1", "c1", IpcMessageType.GetStatus));
        await serverTask2;

        Assert.NotNull(rejected);
        Assert.Equal(IpcMessageType.Rejected, rejected.MessageType);
    }

    [Fact]
    public void WindowsSessionSupervisor_AutoLaunchesOnceOnLogonAndCleansUpOnLogoff()
    {
        int launchCount = 0;
        var supervisor = new WindowsSessionSupervisor();
        supervisor.ConfigureAutoLaunch(sessionId =>
        {
            launchCount++;
            return 4242;
        });

        supervisor.OnSessionEvent(WtsSessionEvent.Logon, 2);
        supervisor.OnSessionEvent(WtsSessionEvent.ConsoleConnect, 2);

        Assert.Equal(1, launchCount);
        Assert.Equal(4242, supervisor.AgentProcessId);
        Assert.True(supervisor.IsSessionAgentRunning);

        supervisor.OnSessionEvent(WtsSessionEvent.Logoff, 2);
        Assert.False(supervisor.IsSessionAgentRunning);
        Assert.Null(supervisor.AgentProcessId);
    }

    [Fact]
    public void WindowsSessionSupervisor_HandlesMissingExecutableSafely()
    {
        var supervisor = new WindowsSessionSupervisor();
        supervisor.ConfigureAutoLaunch(_ => throw new FileNotFoundException("Missing exe"));

        supervisor.OnSessionEvent(WtsSessionEvent.Logon, 3);
        Assert.False(supervisor.IsSessionAgentRunning);
        Assert.Null(supervisor.AgentProcessId);
    }
}
