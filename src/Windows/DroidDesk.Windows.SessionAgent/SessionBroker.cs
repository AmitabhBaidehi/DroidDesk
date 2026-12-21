using DroidDesk.Windows.Contracts;
using DroidDesk.Windows.Core;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Brokers communication between the Session 0 Windows Service and interactive user-session capabilities.
/// </summary>
public sealed class SessionBroker : ISessionBroker
{
    private readonly IScreenCaptureProvider _screenCapture;
    private readonly IInputInjector _inputInjector;

    public SessionBroker(IScreenCaptureProvider screenCapture, IInputInjector inputInjector)
    {
        _screenCapture = screenCapture;
        _inputInjector = inputInjector;
    }

    public Task<bool> IsInteractiveSessionAvailableAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_screenCapture.IsSupported && _inputInjector.IsSupported);
    }

    public async Task<IpcStatusSnapshot?> QueryServiceStatusWithRetryAsync(
        string pipeName = SecureNamedPipeIpc.PipeName,
        CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                return await SecureNamedPipeIpc.QueryStatusAsync(pipeName, 1500, cancellationToken);
            }
            catch (Exception) when (attempt < 3 && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), cancellationToken);
            }
        }

        return null;
    }

    public Task<IpcMessageEnvelope?> SendAgentHeartbeatAsync(
        string pipeName = SecureNamedPipeIpc.PipeName,
        CancellationToken cancellationToken = default)
    {
        var envelope = new IpcMessageEnvelope(
            "1.0",
            Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"),
            IpcMessageType.AgentHeartbeat);
        return SecureNamedPipeIpc.SendEnvelopeAsync(pipeName, envelope, 1500, cancellationToken);
    }

    public async Task RunHeartbeatLoopAsync(
        string pipeName = SecureNamedPipeIpc.PipeName,
        TimeSpan? interval = null,
        CancellationToken cancellationToken = default)
    {
        var period = interval ?? TimeSpan.FromSeconds(15);
        var connected = new IpcMessageEnvelope("1.0", Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), IpcMessageType.AgentConnected);
        try
        {
            await SecureNamedPipeIpc.SendEnvelopeAsync(pipeName, connected, 1500, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(period, cancellationToken);
                await SendAgentHeartbeatAsync(pipeName, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
    }
}
