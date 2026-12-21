using System.ServiceProcess;
using DroidDesk.Windows.SessionAgent;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace DroidDesk.Windows.Service;

/// <summary>
/// Extends <see cref="WindowsServiceLifetime"/> to enable <see cref="ServiceBase.CanHandleSessionChangeEvent"/>
/// and forward OS <see cref="SessionChangeDescription"/> notifications to <see cref="WindowsSessionSupervisor"/>.
/// </summary>
public sealed class DroidDeskServiceLifetime : WindowsServiceLifetime
{
    private readonly WindowsSessionSupervisor _supervisor;

    public DroidDeskServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> optionsAccessor,
        IOptions<WindowsServiceLifetimeOptions> windowsServiceOptionsAccessor,
        WindowsSessionSupervisor supervisor)
        : base(environment, applicationLifetime, loggerFactory, optionsAccessor, windowsServiceOptionsAccessor)
    {
        _supervisor = supervisor;
        CanHandleSessionChangeEvent = true;
    }

    protected override void OnSessionChange(SessionChangeDescription changeDescription)
    {
        base.OnSessionChange(changeDescription);
        var mapped = changeDescription.Reason switch
        {
            SessionChangeReason.SessionLogon => WtsSessionEvent.Logon,
            SessionChangeReason.SessionLogoff => WtsSessionEvent.Logoff,
            SessionChangeReason.SessionLock => WtsSessionEvent.Lock,
            SessionChangeReason.SessionUnlock => WtsSessionEvent.Unlock,
            SessionChangeReason.ConsoleConnect => WtsSessionEvent.ConsoleConnect,
            SessionChangeReason.ConsoleDisconnect => WtsSessionEvent.ConsoleDisconnect,
            _ => (WtsSessionEvent?)null
        };

        if (mapped.HasValue)
        {
            _supervisor.OnSessionEvent(mapped.Value, (uint)changeDescription.SessionId);
        }
    }
}
