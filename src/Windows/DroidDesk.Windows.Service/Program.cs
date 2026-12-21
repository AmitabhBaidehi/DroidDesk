using DroidDesk.Windows.Commands;
using DroidDesk.Windows.Contracts;
using DroidDesk.Windows.Core;
using DroidDesk.Windows.Files;
using DroidDesk.Windows.Input;
using DroidDesk.Windows.Monitoring;
using DroidDesk.Windows.ScreenCapture;
using DroidDesk.Windows.Service;
using DroidDesk.Windows.SessionAgent;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "DroidDeskAgent";
});
builder.Services.AddSingleton(_ =>
{
    var supervisor = new WindowsSessionSupervisor();
    var agentExe = Path.Combine(AppContext.BaseDirectory, "DroidDesk.Windows.SessionAgent.exe");
    supervisor.ConfigureAutoLaunch(sessionId =>
    {
        if (!File.Exists(agentExe))
        {
            throw new FileNotFoundException("SessionAgent executable not found.", agentExe);
        }
        return supervisor.LaunchInUserSession(sessionId, agentExe, string.Empty);
    });
    return supervisor;
});
if (Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
{
    builder.Services.AddSingleton<IHostLifetime, DroidDeskServiceLifetime>();
}

var secretDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "DroidDesk",
    "Secrets");

if (!OperatingSystem.IsWindows())
{
    throw new PlatformNotSupportedException("DroidDesk.Windows.Service requires Windows.");
}

builder.Services.AddSingleton<ISecretStore>(sp =>
    new DpapiSecretStore(secretDir, sp.GetRequiredService<ILogger<DpapiSecretStore>>()));
builder.Services.AddSingleton<WindowsDeviceIdentityService>();
builder.Services.AddSingleton(_ => new HttpClient
{
    BaseAddress = new Uri(builder.Configuration["Backend:BaseUrl"] ?? "https://localhost:5001"),
    Timeout = TimeSpan.FromSeconds(15)
});
builder.Services.AddSingleton<BackendCommunicationService>();

builder.Services.AddSingleton<ISystemMonitor, SystemMonitorService>();
builder.Services.AddSingleton<IAllowlistedCommandExecutor, AllowlistedCommandExecutor>();
builder.Services.AddSingleton<ISandboxedFileService>(_ =>
    new SandboxedFileService(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["shared_drop"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DroidDesk", "Drop")
    }));
builder.Services.AddSingleton<IScreenCaptureProvider, ScreenCaptureStub>();
builder.Services.AddSingleton<IInputInjector, InputInjectorStub>();
builder.Services.AddSingleton<ISessionBroker, SessionBroker>();
builder.Services.AddHostedService<AgentWorker>();

var host = builder.Build();
host.Run();
