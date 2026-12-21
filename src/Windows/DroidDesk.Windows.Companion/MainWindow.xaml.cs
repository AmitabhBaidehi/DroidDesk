using System.Security.Cryptography;
using System.Windows;
using DroidDesk.Windows.Core;
using Forms = System.Windows.Forms;

namespace DroidDesk.Windows.Companion;

public partial class MainWindow : Window
{
    private readonly Forms.NotifyIcon _trayIcon;
    private bool _explicitExit;

    private readonly System.Windows.Threading.DispatcherTimer _pollTimer;

    public MainWindow()
    {
        InitializeComponent();
        _pollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _pollTimer.Tick += async (_, _) =>
        {
            await RefreshStatusAsync();
            await CheckPendingPairingAsync();
        };
        _pollTimer.Start();

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "DroidDesk Workstation Companion",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open DroidDesk", null, (_, _) => Dispatcher.Invoke(() => { Show(); WindowState = WindowState.Normal; Activate(); }));
        menu.Items.Add("Exit Companion", null, (_, _) => Dispatcher.Invoke(ExitCompanion));
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() => { Show(); WindowState = WindowState.Normal; Activate(); });

        Loaded += async (_, _) => await RefreshStatusAsync();
        Closing += (_, e) =>
        {
            if (!_explicitExit)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    private void ShowPanel(System.Windows.Controls.StackPanel active)
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        PairingPanel.Visibility = Visibility.Collapsed;
        DiagnosticsPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        active.Visibility = Visibility.Visible;
    }

    private void OnNavOverview(object sender, RoutedEventArgs e) => ShowPanel(OverviewPanel);
    private void OnNavPairing(object sender, RoutedEventArgs e) => ShowPanel(PairingPanel);
    private void OnNavDiagnostics(object sender, RoutedEventArgs e) => ShowPanel(DiagnosticsPanel);
    private void OnNavSettings(object sender, RoutedEventArgs e) => ShowPanel(SettingsPanel);
    private async void OnRefreshStatus(object sender, RoutedEventArgs e) => await RefreshStatusAsync();

    private async Task CheckPendingPairingAsync()
    {
        try
        {
            var secretDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DroidDesk", "Secrets");
            var secretStore = new DpapiSecretStore(secretDir, Microsoft.Extensions.Logging.Abstractions.NullLogger<DpapiSecretStore>.Instance);
            var identity = new WindowsDeviceIdentityService(secretStore, Microsoft.Extensions.Logging.Abstractions.NullLogger<WindowsDeviceIdentityService>.Instance);
            await identity.InitializeOrLoadPublicKeyAsync();
            if (identity.GetDeviceId() is null) return;
            var baseUrl = ResolveBackendBaseUrl();
            using var http = new System.Net.Http.HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(5) };
            var backend = new BackendCommunicationService(http, identity, Microsoft.Extensions.Logging.Abstractions.NullLogger<BackendCommunicationService>.Instance);
            var pending = await backend.GetPendingPairingAsync();
            _lastPairingPollStatus = $"Backend: {baseUrl}\nLast Poll: {DateTimeOffset.UtcNow:HH:mm:ss} UTC\nPending: {(pending is not null ? "1" : "0")}\nLast Error: None";
            UpdateDiagnosticsText();
            if (pending is not null)
            {
                _pendingPairingSessionId = pending.PairingSessionId;
                PendingPairingText.Text = $"Incoming pairing request from {pending.InitiatingDeviceId}";
                PendingApprovalPanel.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            var errSummary = $"{ex.GetType().Name}: {ex.Message}";
            _lastPairingPollStatus = $"Last Poll: {DateTimeOffset.UtcNow:HH:mm:ss} UTC\nLast Error: {errSummary}";
            UpdateDiagnosticsText();
        }
    }

    private string _lastIpcStatus = $"IPC Pipe: {SecureNamedPipeIpc.PipeName}\nStatus: Checking...";
    private string _lastPairingPollStatus = "Pairing Poll: Not started";

    private void UpdateDiagnosticsText()
    {
        DiagnosticsText.Text = $"{_lastIpcStatus}\n\n{_lastPairingPollStatus}";
    }

    private Guid? _pendingPairingSessionId;

    private async void OnApprovePairing(object sender, RoutedEventArgs e) => await HandlePairingDecisionAsync(true);

    private async void OnRejectPairing(object sender, RoutedEventArgs e) => await HandlePairingDecisionAsync(false);

    private async Task HandlePairingDecisionAsync(bool approve)
    {
        if (_pendingPairingSessionId is null) return;
        try
        {
            var secretDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DroidDesk", "Secrets");
            var secretStore = new DpapiSecretStore(secretDir, Microsoft.Extensions.Logging.Abstractions.NullLogger<DpapiSecretStore>.Instance);
            var identity = new WindowsDeviceIdentityService(secretStore, Microsoft.Extensions.Logging.Abstractions.NullLogger<WindowsDeviceIdentityService>.Instance);
            await identity.InitializeOrLoadPublicKeyAsync();
            var baseUrl = ResolveBackendBaseUrl();
            using var http = new System.Net.Http.HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(10) };
            var backend = new BackendCommunicationService(http, identity, Microsoft.Extensions.Logging.Abstractions.NullLogger<BackendCommunicationService>.Instance);
            await backend.ApprovePairingAsync(_pendingPairingSessionId.Value, approve);
            PendingApprovalPanel.Visibility = Visibility.Collapsed;
            _pendingPairingSessionId = null;
            PairingExpiryText.Text = approve ? "Pairing approved!" : "Pairing rejected.";
        }
        catch (Exception ex)
        {
            PairingExpiryText.Text = $"Approval error: {ex.Message}";
        }
    }

    private async void OnGeneratePairingCode(object sender, RoutedEventArgs e)
    {
        PairingCodeText.Text = "Requesting challenge from server...";
        PairingExpiryText.Text = "Please wait...";
        try
        {
            var secretDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DroidDesk", "Secrets");
            var secretStore = new DpapiSecretStore(secretDir, Microsoft.Extensions.Logging.Abstractions.NullLogger<DpapiSecretStore>.Instance);
            var identity = new WindowsDeviceIdentityService(secretStore, Microsoft.Extensions.Logging.Abstractions.NullLogger<WindowsDeviceIdentityService>.Instance);
            await identity.InitializeOrLoadPublicKeyAsync();

            var baseUrl = ResolveBackendBaseUrl();
            using var http = new System.Net.Http.HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(10) };
            var backend = new BackendCommunicationService(http, identity, Microsoft.Extensions.Logging.Abstractions.NullLogger<BackendCommunicationService>.Instance);
            var challenge = await backend.CreatePairingChallengeAsync(180);
            var deviceId = identity.GetDeviceId()?.ToString("D") ?? Guid.Empty.ToString("D");
            var bootstrapJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                targetDeviceId = deviceId,
                targetDeviceName = Environment.MachineName,
                challengeToken = challenge.ChallengeToken,
                expiresAtUtc = challenge.ExpiresAtUtc.ToString("O"),
                serverBaseUrl = baseUrl
            });

            using var qrGenerator = new QRCoder.QRCodeGenerator();
            using var qrData = qrGenerator.CreateQrCode(bootstrapJson, QRCoder.QRCodeGenerator.ECCLevel.Q);
            using var qrCode = new QRCoder.PngByteQRCode(qrData);
            var qrBytes = qrCode.GetGraphic(8);
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            using (var ms = new System.IO.MemoryStream(qrBytes))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.StreamSource = ms;
                bitmap.EndInit();
                bitmap.Freeze();
            }
            var displayCode = challenge.ShortCode is { Length: 6 } sc ? $"{sc[..3]} {sc[3..]}" : "------";
            PairingQrImage.Source = bitmap;
            PairingQrImage.Visibility = Visibility.Visible;
            PairingCodeText.Text = $"Code: {displayCode}";
            PairingExpiryText.Text = $"Expires at: {challenge.ExpiresAtUtc:HH:mm:ss} UTC";
        }
        catch (Exception ex)
        {
            PairingCodeText.Text = "Pairing failed";
            PairingExpiryText.Text = $"Error: {ex.Message}";
        }
    }

    private async Task RefreshStatusAsync()
    {
        try
        {
            var snapshot = await SecureNamedPipeIpc.QueryStatusAsync();
            if (snapshot is not null)
            {
                ServiceStatusText.Text = $"Agent Service: {snapshot.ServiceStatus} (DroidDeskAgent)";
                RegistrationStatusText.Text = snapshot.IsRegistered ? $"Registration: Registered ({snapshot.DeviceId})" : "Registration: Pending";
                RemoteSessionText.Text = snapshot.HasActiveRemoteSession ? "Active Remote Session: Connected" : "Active Remote Session: None";
                ActionHintText.Text = "Workstation is healthy and ready for remote connections.";
                _lastIpcStatus = $"IPC Pipe: {SecureNamedPipeIpc.PipeName}\nService: {snapshot.ServiceStatus}\nRegistered: {snapshot.IsRegistered}";
                UpdateDiagnosticsText();
            }
        }
        catch
        {
            ServiceStatusText.Text = "Agent Service: Not Running";
            RegistrationStatusText.Text = "Registration: Unavailable";
            ActionHintText.Text = "Action Required: Start the DroidDeskAgent Windows Service (or run install-service.ps1 as Administrator).";
            _lastIpcStatus = $"IPC Pipe: {SecureNamedPipeIpc.PipeName}\nStatus: Cannot reach Windows Agent service.";
            UpdateDiagnosticsText();
        }
    }

    private static string ResolveBackendBaseUrl()
    {
        var envUrl = Environment.GetEnvironmentVariable("DROIDDESK_BACKEND_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
        {
            return envUrl.TrimEnd('/');
        }

        try
        {
            var configPath = System.IO.Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (System.IO.File.Exists(configPath))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(configPath));
                if (doc.RootElement.TryGetProperty("Backend", out var backend) &&
                    backend.TryGetProperty("BaseUrl", out var baseUrlProp))
                {
                    var configured = baseUrlProp.GetString();
                    if (!string.IsNullOrWhiteSpace(configured))
                    {
                        return configured.TrimEnd('/');
                    }
                }
            }
        }
        catch
        {
            // Fall back to default local Control Plane URL if config cannot be parsed.
        }

        return "https://localhost:5001";
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => ExitCompanion();

    private void ExitCompanion()
    {
        _explicitExit = true;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        System.Windows.Application.Current.Shutdown();
    }
}
