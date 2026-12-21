package com.droiddesk.android

import android.content.Context
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CallEnd
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.ChevronRight
import androidx.compose.material.icons.filled.Computer
import androidx.compose.material.icons.filled.Devices
import androidx.compose.material.icons.filled.HelpOutline
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Keyboard
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.filled.MoreHoriz
import androidx.compose.material.icons.filled.Mouse
import androidx.compose.material.icons.filled.Notifications
import androidx.compose.material.icons.filled.Palette
import androidx.compose.material.icons.filled.Password
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.ScreenShare
import androidx.compose.material.icons.filled.Security
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Speed
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.viewmodel.compose.viewModel
import com.droiddesk.android.ui.CommandCenterScreen
import com.droiddesk.android.ui.DiskPartitionsCard
import com.droiddesk.android.ui.DroidDeskScreen
import com.droiddesk.android.ui.FileManagerScreen
import com.droiddesk.android.ui.MainUiState
import com.droiddesk.android.ui.MainViewModel
import com.droiddesk.android.ui.NetworkAdaptersCard
import com.droiddesk.android.ui.PerCoreCpuCard
import com.droiddesk.android.ui.PowerControlsScreen
import com.droiddesk.android.ui.RemoteConnectionState
import com.droiddesk.android.ui.TelemetryHistoryChartCard
import com.droiddesk.android.ui.TelemetryStatusBanner
import com.droiddesk.android.ui.TopProcessesCard
import com.droiddesk.android.ui.formatBytes
import com.droiddesk.android.ui.formatRate
import com.droiddesk.android.ui.formatUptime
import com.droiddesk.android.ui.theme.AuroraCyan
import com.droiddesk.android.ui.theme.AuroraViolet
import com.droiddesk.android.ui.theme.CobaltBlue
import com.droiddesk.android.ui.components.AuroraActionTile
import com.droiddesk.android.ui.components.AuroraEmptyState
import com.droiddesk.android.ui.components.AuroraMetricCard
import com.droiddesk.android.ui.components.WorkstationHeroCard
import com.droiddesk.android.ui.theme.DarkNavy950
import com.droiddesk.android.ui.theme.DroidDeskTheme
import com.droiddesk.android.ui.theme.PureWhite
import com.droiddesk.android.ui.theme.StatusError
import com.droiddesk.android.ui.theme.StatusOffline
import com.droiddesk.android.ui.theme.StatusOnline
import com.droiddesk.android.ui.theme.ThemeMode
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.unit.IntSize
import com.droiddesk.android.webrtc.AndroidWebRtcClient
import com.droiddesk.android.webrtc.RemoteInputCoordinateMapper
import kotlinx.coroutines.delay
import org.webrtc.SurfaceViewRenderer
import java.util.Locale

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            val viewModel: MainViewModel = viewModel()
            val state by viewModel.uiState.collectAsState()
            val prefs = remember { getSharedPreferences("droiddesk_prefs", Context.MODE_PRIVATE) }

            LaunchedEffect(Unit) {
                viewModel.initPrefs(prefs)
                val savedTheme = prefs.getString("theme_mode", ThemeMode.System.name)
                val mode = runCatching { ThemeMode.valueOf(savedTheme ?: ThemeMode.System.name) }.getOrDefault(ThemeMode.System)
                viewModel.setThemeMode(mode)
            }

            DroidDeskTheme(themeMode = state.themeMode) {
                Surface(modifier = Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.background) {
                    DroidDeskApp(
                        viewModel = viewModel,
                        onSaveTheme = { mode ->
                            prefs.edit().putString("theme_mode", mode.name).apply()
                            viewModel.setThemeMode(mode)
                        },
                        onCompleteOnboarding = {
                            prefs.edit().putBoolean("onboarding_done", true).apply()
                            viewModel.completeOnboarding()
                        },
                        isOnboardingDone = { prefs.getBoolean("onboarding_done", false) }
                    )
                }
            }
        }
    }
}

@Composable
fun DroidDeskApp(
    viewModel: MainViewModel = viewModel(),
    onSaveTheme: (ThemeMode) -> Unit = { viewModel.setThemeMode(it) },
    onCompleteOnboarding: () -> Unit = { viewModel.completeOnboarding() },
    isOnboardingDone: () -> Boolean = { false }
) {
    val state by viewModel.uiState.collectAsState()

    BackHandler(enabled = state.currentScreen !in setOf(DroidDeskScreen.Splash, DroidDeskScreen.Onboarding, DroidDeskScreen.WelcomePairing)) {
        viewModel.navigateBack()
    }

    when (state.currentScreen) {
        DroidDeskScreen.Splash -> {
            SplashScreen { viewModel.finishSplash(isOnboardingDone()) }
            return
        }
        DroidDeskScreen.Onboarding -> {
            OnboardingScreen(onCompleteOnboarding)
            return
        }
        DroidDeskScreen.RemoteDesktopViewer -> {
            RemoteDesktopViewerScreen(state, viewModel)
            return
        }
        else -> Unit
    }

    val showBottomBar = state.currentScreen in setOf(
        DroidDeskScreen.WelcomePairing,
        DroidDeskScreen.DeviceDashboard,
        DroidDeskScreen.ConnectionStatus,
        DroidDeskScreen.Settings
    )

    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        bottomBar = {
            if (showBottomBar) {
                NavigationBar(containerColor = MaterialTheme.colorScheme.surface) {
                    NavigationBarItem(
                        selected = state.currentScreen == DroidDeskScreen.WelcomePairing,
                        onClick = { viewModel.navigateTo(DroidDeskScreen.WelcomePairing) },
                        icon = { Icon(Icons.Default.Home, contentDescription = "Home") },
                        label = { Text("Home") }
                    )
                    NavigationBarItem(
                        selected = state.currentScreen == DroidDeskScreen.DeviceDashboard,
                        onClick = { viewModel.navigateTo(DroidDeskScreen.DeviceDashboard) },
                        icon = { Icon(Icons.Default.Devices, contentDescription = "Devices") },
                        label = { Text("Devices") }
                    )
                    NavigationBarItem(
                        selected = state.currentScreen == DroidDeskScreen.ConnectionStatus,
                        onClick = { viewModel.navigateTo(DroidDeskScreen.ConnectionStatus) },
                        icon = { Icon(Icons.Default.ScreenShare, contentDescription = "Sessions") },
                        label = { Text("Sessions") }
                    )
                    NavigationBarItem(
                        selected = state.currentScreen == DroidDeskScreen.Settings,
                        onClick = { viewModel.navigateTo(DroidDeskScreen.Settings) },
                        icon = { Icon(Icons.Default.Settings, contentDescription = "Settings") },
                        label = { Text("Settings") }
                    )
                }
            }
        }
    ) { innerPadding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding)
                .padding(horizontal = 20.dp, vertical = 16.dp)
                .verticalScroll(rememberScrollState())
        ) {
            if (state.currentScreen != DroidDeskScreen.WelcomePairing) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    IconButton(onClick = { viewModel.navigateBack() }) {
                        Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back")
                    }
                    Text(
                        text = when (state.currentScreen) {
                            DroidDeskScreen.PairingMethod -> "Add Workstation"
                            DroidDeskScreen.QrScanner -> "Scan QR Code"
                            DroidDeskScreen.ManualPairing -> "Enter Pairing Code"
                            DroidDeskScreen.PairingConfirmation -> "Confirm Workstation"
                            DroidDeskScreen.DeviceDashboard -> "Workstation"
                            DroidDeskScreen.DeviceDetails -> "Device Details"
                            DroidDeskScreen.FileManager -> "File Manager"
                            DroidDeskScreen.CommandCenter -> "Command Center"
                            DroidDeskScreen.PowerControls -> "Power Controls"
                            DroidDeskScreen.ConnectionStatus -> "Diagnostics"
                            DroidDeskScreen.Settings -> "Settings"
                            else -> "DroidDesk"
                        },
                        style = MaterialTheme.typography.headlineSmall
                    )
                }
            }

            state.errorMessage?.let { err ->
                Surface(
                    shape = RoundedCornerShape(10.dp),
                    border = BorderStroke(1.dp, StatusError),
                    color = MaterialTheme.colorScheme.surface,
                    modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp)
                ) {
                    Text(err, color = StatusError, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(12.dp))
                }
            }

            when (state.currentScreen) {
                DroidDeskScreen.WelcomePairing -> HomeScreen(state, viewModel)
                DroidDeskScreen.PairingMethod -> PairingMethodScreen(viewModel)
                DroidDeskScreen.QrScanner -> QrScannerScreen(viewModel)
                DroidDeskScreen.ManualPairing -> ManualPairingScreen(state, viewModel)
                DroidDeskScreen.PairingConfirmation -> PairingConfirmationScreen(state, viewModel)
                DroidDeskScreen.DeviceDashboard -> DeviceDashboardScreen(state, viewModel)
                DroidDeskScreen.DeviceDetails -> DeviceDetailsScreen(state, viewModel)
                DroidDeskScreen.FileManager -> FileManagerScreen(state, viewModel)
                DroidDeskScreen.CommandCenter -> CommandCenterScreen(state, viewModel)
                DroidDeskScreen.PowerControls -> PowerControlsScreen(state, viewModel)
                DroidDeskScreen.ConnectionStatus -> ConnectionStatusScreen(state, viewModel)
                DroidDeskScreen.Settings -> SettingsScreen(state, viewModel, onSaveTheme)
                else -> Unit
            }
        }
    }
}

@Composable
private fun SplashScreen(onFinished: () -> Unit) {
    LaunchedEffect(Unit) {
        delay(1200)
        onFinished()
    }
    Box(modifier = Modifier.fillMaxSize().background(DarkNavy950), contentAlignment = Alignment.Center) {
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Surface(shape = RoundedCornerShape(16.dp), color = CobaltBlue, modifier = Modifier.size(68.dp)) {
                Box(contentAlignment = Alignment.Center) {
                    Icon(Icons.Default.Computer, contentDescription = "DroidDesk", tint = PureWhite, modifier = Modifier.size(36.dp))
                }
            }
            Text("DroidDesk", style = MaterialTheme.typography.headlineMedium, color = PureWhite)
            Text("Secure Remote Desktop & Workstation Management", style = MaterialTheme.typography.bodyMedium, color = PureWhite.copy(alpha = 0.7f))
            Spacer(modifier = Modifier.height(12.dp))
            CircularProgressIndicator(color = CobaltBlue, modifier = Modifier.size(24.dp), strokeWidth = 2.dp)
        }
    }
}

@Composable
private fun OnboardingScreen(onComplete: () -> Unit) {
    val slides = listOf(
        "Control Your Windows PC Anywhere" to "Securely connect, monitor and remotely access your workstations from your mobile device.",
        "Cryptographic Device Pairing" to "Every connection uses ECDSA P-256 device identity and WebRTC DTLS-SRTP encryption.",
        "Live System Health" to "Track CPU, memory, disk, and active sessions in real time."
    )
    var page by remember { mutableIntStateOf(0) }

    Column(
        modifier = Modifier.fillMaxSize().padding(24.dp),
        verticalArrangement = Arrangement.SpaceBetween,
        horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Spacer(modifier = Modifier.height(24.dp))
        Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(14.dp)) {
            Surface(shape = RoundedCornerShape(16.dp), color = CobaltBlue, modifier = Modifier.size(64.dp)) {
                Box(contentAlignment = Alignment.Center) {
                    Icon(Icons.Default.Computer, contentDescription = null, tint = PureWhite, modifier = Modifier.size(34.dp))
                }
            }
            Text(slides[page].first, style = MaterialTheme.typography.headlineSmall)
            Text(slides[page].second, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(top = 8.dp)) {
                slides.indices.forEach { idx ->
                    Box(modifier = Modifier.size(if (idx == page) 10.dp else 6.dp).clip(CircleShape).background(if (idx == page) CobaltBlue else MaterialTheme.colorScheme.outline))
                }
            }
        }
        Column(verticalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            Button(
                onClick = { if (page < slides.lastIndex) page++ else onComplete() },
                shape = RoundedCornerShape(10.dp),
                modifier = Modifier.fillMaxWidth().height(48.dp)
            ) {
                Text(if (page < slides.lastIndex) "Next" else "Get Started ->")
            }
            TextButton(onClick = onComplete, modifier = Modifier.fillMaxWidth()) {
                Text("I already have an account")
            }
        }
    }
}

@Composable
private fun HomeScreen(state: MainUiState, viewModel: MainViewModel) {
    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        // Top Header Bar
        Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Surface(shape = RoundedCornerShape(8.dp), color = CobaltBlue, modifier = Modifier.size(32.dp)) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(Icons.Default.Computer, contentDescription = null, tint = PureWhite, modifier = Modifier.size(18.dp))
                    }
                }
                Text("DroidDesk", style = MaterialTheme.typography.titleMedium)
            }
            Icon(Icons.Default.Notifications, contentDescription = "Notifications", tint = MaterialTheme.colorScheme.onSurfaceVariant)
        }

        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text("Good day!", style = MaterialTheme.typography.headlineMedium)
            Text("Your workstations at a glance.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }

        Button(
            onClick = { viewModel.navigateTo(DroidDeskScreen.PairingMethod) },
            shape = RoundedCornerShape(10.dp),
            modifier = Modifier.fillMaxWidth().height(48.dp)
        ) {
            Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
            Spacer(modifier = Modifier.size(8.dp))
            Text("Add Workstation")
        }

        Text("Workstations (${if (state.pairedDevice == null) 0 else 1})", style = MaterialTheme.typography.titleMedium)

        Surface(
            shape = RoundedCornerShape(12.dp),
            border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
            color = MaterialTheme.colorScheme.surface,
            modifier = Modifier.fillMaxWidth().clickable {
                if (state.pairedDevice != null) viewModel.navigateTo(DroidDeskScreen.DeviceDashboard)
            }
        ) {
            Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                if (state.pairedDevice == null) {
                    Text("No workstation paired yet", style = MaterialTheme.typography.titleMedium)
                    Text("Tap + Add Workstation to pair your Windows 11 PC.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                } else {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        Icon(Icons.Default.Computer, contentDescription = null, tint = CobaltBlue)
                        Column {
                            Text(state.pairedDevice.deviceName, style = MaterialTheme.typography.titleMedium)
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Box(modifier = Modifier.size(8.dp).clip(CircleShape).background(if (state.pairedDevice.isOnline) StatusOnline else StatusOffline))
                                Text(if (state.pairedDevice.isOnline) "Online - ${state.pairedDevice.windowsVersion}" else "Offline", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text("CPU", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            LinearProgressIndicator(progress = { (state.pairedDevice.cpuUsagePercent / 100.0).toFloat().coerceIn(0f, 1f) }, modifier = Modifier.fillMaxWidth().height(6.dp).clip(RoundedCornerShape(3.dp)))
                        }
                        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text("RAM", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            LinearProgressIndicator(progress = { (state.pairedDevice.ramUsagePercent / 100.0).toFloat().coerceIn(0f, 1f) }, modifier = Modifier.fillMaxWidth().height(6.dp).clip(RoundedCornerShape(3.dp)))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun PairingMethodScreen(viewModel: MainViewModel) {
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text("Pair a Windows Workstation", style = MaterialTheme.typography.titleMedium)
        Text("Connect your Windows PC with DroidDesk in a few simple steps.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        PairingOptionCard(Icons.Default.QrCodeScanner, "Scan QR Code", "Recommended and fastest (from Windows Companion)") {
            viewModel.navigateTo(DroidDeskScreen.QrScanner)
        }
        PairingOptionCard(Icons.Default.Password, "Enter Pairing Code", "Use a 6-8 digit code") {
            viewModel.navigateTo(DroidDeskScreen.ManualPairing)
        }
        PairingOptionCard(Icons.Default.HelpOutline, "How to Pair?", "Open DroidDesk Windows Companion -> Pair Mobile Device") {}
    }
}

@Composable
private fun PairingOptionCard(icon: ImageVector, title: String, subtitle: String, onClick: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(12.dp),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
        color = MaterialTheme.colorScheme.surface,
        modifier = Modifier.fillMaxWidth().clickable(onClick = onClick)
    ) {
        Row(modifier = Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(14.dp)) {
            Surface(shape = RoundedCornerShape(10.dp), color = CobaltBlue.copy(alpha = 0.12f), modifier = Modifier.size(42.dp)) {
                Box(contentAlignment = Alignment.Center) {
                    Icon(icon, contentDescription = null, tint = CobaltBlue)
                }
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(title, style = MaterialTheme.typography.titleMedium)
                Text(subtitle, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Icon(Icons.Default.ChevronRight, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun QrScannerScreen(viewModel: MainViewModel) {
    var qrInput by remember { mutableStateOf("") }
    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        Text("Scan the QR code shown in DroidDesk Windows Companion.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        OutlinedTextField(value = qrInput, onValueChange = { qrInput = it }, label = { Text("QR Bootstrap Payload") }, modifier = Modifier.fillMaxWidth())
        Button(onClick = { viewModel.onQrScanned(qrInput) }, shape = RoundedCornerShape(10.dp), modifier = Modifier.fillMaxWidth().height(48.dp)) {
            Text("Verify Payload")
        }
    }
}

@Composable
private fun ManualPairingScreen(state: MainUiState, viewModel: MainViewModel) {
    var code by remember { mutableStateOf("") }
    var serverUrl by remember { mutableStateOf(state.serverBaseUrl) }
    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        Text("Enter the one-time pairing code displayed in DroidDesk Windows Companion.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        OutlinedTextField(value = code, onValueChange = { code = it }, label = { Text("Pairing Code") }, modifier = Modifier.fillMaxWidth())
        OutlinedTextField(value = serverUrl, onValueChange = { serverUrl = it }, label = { Text("Control Plane Address") }, modifier = Modifier.fillMaxWidth())
        Button(onClick = { viewModel.onManualCodeSubmitted(code, serverUrl) }, shape = RoundedCornerShape(10.dp), modifier = Modifier.fillMaxWidth().height(48.dp)) {
            Text("Continue")
        }
    }
}

@Composable
private fun PairingConfirmationScreen(state: MainUiState, viewModel: MainViewModel) {
    val bootstrap = state.pendingBootstrap
    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        Surface(
            shape = RoundedCornerShape(12.dp),
            border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
            color = MaterialTheme.colorScheme.surface,
            modifier = Modifier.fillMaxWidth()
        ) {
            Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (bootstrap == null) {
                    Text("No pending pairing request.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                } else {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        Icon(Icons.Default.CheckCircle, contentDescription = null, tint = StatusOnline)
                        Text(bootstrap.targetDeviceName, style = MaterialTheme.typography.titleMedium)
                    }
                    HorizontalDivider(color = MaterialTheme.colorScheme.outline)
                    MetricRow("Device ID", bootstrap.targetDeviceId)
                    MetricRow("Expires", bootstrap.expiresAtUtc)
                }
            }
        }
        if (bootstrap != null) {
            Button(onClick = { viewModel.confirmPairing() }, shape = RoundedCornerShape(10.dp), modifier = Modifier.fillMaxWidth().height(48.dp)) {
                Text("Confirm & Pair")
            }
        }
    }
}

@Composable
private fun DeviceDashboardScreen(state: MainUiState, viewModel: MainViewModel) {
    val device = state.pairedDevice
    val tel = state.telemetry
    val snap = tel.snapshot

    val lifecycleOwner = androidx.lifecycle.compose.LocalLifecycleOwner.current
    DisposableEffect(lifecycleOwner, device?.deviceId) {
        val observer = androidx.lifecycle.LifecycleEventObserver { _, event ->
            when (event) {
                androidx.lifecycle.Lifecycle.Event.ON_RESUME -> if (device != null) viewModel.startTelemetryPolling()
                androidx.lifecycle.Lifecycle.Event.ON_PAUSE -> viewModel.stopTelemetryPolling()
                else -> {}
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        if (device != null && lifecycleOwner.lifecycle.currentState.isAtLeast(androidx.lifecycle.Lifecycle.State.RESUMED)) {
            viewModel.startTelemetryPolling()
        }
        onDispose {
            lifecycleOwner.lifecycle.removeObserver(observer)
            viewModel.stopTelemetryPolling()
        }
    }

    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        if (device == null) {
            AuroraEmptyState(
                title = "No paired workstation",
                description = "Pair a Windows 11 PC to view live telemetry and start a remote session.",
                actionLabel = "Add Workstation",
                onAction = { viewModel.navigateTo(DroidDeskScreen.PairingMethod) }
            )
        } else {
            val isOffline = tel.isAgentOffline || (!device.isOnline && snap == null)
            WorkstationHeroCard(
                deviceName = device.deviceName,
                subtitle = "${snap?.windowsVersion ?: device.windowsVersion} • Agent ${snap?.agentVersion ?: device.agentVersion}",
                isOnline = !tel.isAgentOffline && (snap != null || device.isOnline),
                onConnectClick = { viewModel.startRemoteSession("live-session") }
            )

            TelemetryStatusBanner(
                errorMessage = tel.errorMessage,
                isOffline = tel.isAgentOffline,
                onRetry = { viewModel.refreshLiveTelemetry(force = true) }
            )

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "System Metrics",
                    style = MaterialTheme.typography.titleMedium,
                    color = MaterialTheme.colorScheme.onBackground
                )
                TextButton(
                    onClick = { viewModel.refreshLiveTelemetry(force = true) },
                    enabled = !tel.isLoading
                ) {
                    Text(if (tel.isLoading) "Refreshing..." else "Refresh")
                }
            }

            // Never fabricate 0% when live telemetry is unavailable or offline.
            val cpuPct = if (isOffline) null else snap?.cpuPercent
            val ramPct = if (isOffline) null else snap?.memoryPercent
            val disk0 = if (isOffline) null else snap?.disks?.firstOrNull()

            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                AuroraMetricCard(
                    title = "CPU",
                    valueText = cpuPct?.let { "${String.format(Locale.US, "%.1f", it)}%" } ?: "--",
                    progress = cpuPct?.let { (it / 100.0).toFloat() },
                    accentColor = CobaltBlue,
                    modifier = Modifier.weight(1f)
                )
                AuroraMetricCard(
                    title = "Memory",
                    valueText = ramPct?.let { "${String.format(Locale.US, "%.1f", it)}%" } ?: "--",
                    progress = ramPct?.let { (it / 100.0).toFloat() },
                    accentColor = AuroraViolet,
                    modifier = Modifier.weight(1f)
                )
                AuroraMetricCard(
                    title = disk0?.let { "Disk (${it.driveLetter})" } ?: "Disk",
                    valueText = disk0?.let { "${String.format(Locale.US, "%.1f", it.usagePercent)}%" } ?: "--",
                    progress = disk0?.let { (it.usagePercent / 100.0).toFloat() },
                    accentColor = AuroraCyan,
                    modifier = Modifier.weight(1f)
                )
            }

            if (snap != null && !isOffline) {
                Surface(
                    shape = RoundedCornerShape(12.dp),
                    border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
                    color = MaterialTheme.colorScheme.surface,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 14.dp, vertical = 10.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            "↓ ${formatRate(snap.downloadBytesPerSec)}  ↑ ${formatRate(snap.uploadBytesPerSec)}",
                            style = MaterialTheme.typography.labelMedium,
                            color = AuroraCyan
                        )
                        Text(
                            "Uptime ${formatUptime(snap.uptimeSeconds)}",
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                }
            }

            Text(
                text = "Quick Actions",
                style = MaterialTheme.typography.titleMedium,
                color = MaterialTheme.colorScheme.onBackground
            )
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                AuroraActionTile(
                    title = "Remote Desktop",
                    icon = Icons.Default.Computer,
                    accentColor = CobaltBlue,
                    onClick = { viewModel.startRemoteSession("live-session") },
                    modifier = Modifier.weight(1f)
                )
                AuroraActionTile(
                    title = "Command Center",
                    icon = Icons.Default.Info,
                    accentColor = AuroraViolet,
                    onClick = { viewModel.navigateTo(DroidDeskScreen.CommandCenter) },
                    modifier = Modifier.weight(1f)
                )
            }
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                AuroraActionTile(
                    title = "Power Controls",
                    icon = Icons.Default.Settings,
                    accentColor = StatusError,
                    onClick = { viewModel.navigateTo(DroidDeskScreen.PowerControls) },
                    modifier = Modifier.weight(1f)
                )
                AuroraActionTile(
                    title = "Details",
                    icon = Icons.Default.MoreHoriz,
                    accentColor = AuroraCyan,
                    onClick = { viewModel.navigateTo(DroidDeskScreen.DeviceDetails) },
                    modifier = Modifier.weight(1f)
                )
            }

            AuroraActionTile(
                title = "Remote Files",
                icon = Icons.Default.Folder,
                accentColor = AuroraViolet,
                onClick = { viewModel.navigateTo(DroidDeskScreen.FileManager) },
                modifier = Modifier.fillMaxWidth()
            )

            Text(
                text = "Workstation Information",
                style = MaterialTheme.typography.titleMedium,
                color = MaterialTheme.colorScheme.onBackground
            )
            Surface(
                shape = RoundedCornerShape(16.dp),
                border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
                color = MaterialTheme.colorScheme.surface,
                modifier = Modifier.fillMaxWidth()
            ) {
                Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    MetricRow("Operating System", snap?.windowsVersion ?: device.windowsVersion)
                    MetricRow("Processor", snap?.processorName ?: "--")
                    MetricRow("Memory", snap?.let { "${formatBytes(it.memoryUsedBytes)} / ${formatBytes(it.memoryTotalBytes)}" } ?: "--")
                    MetricRow("Agent Version", snap?.agentVersion ?: device.agentVersion)
                    MetricRow("Last Telemetry", tel.lastSuccessUtc?.take(19)?.replace('T', ' ')?.plus(" UTC") ?: "Unavailable")
                }
            }
        }
    }
}

@Composable
private fun MetricRow(label: String, value: String) {
    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, style = MaterialTheme.typography.labelMedium)
    }
}

@Composable
private fun DeviceDetailsScreen(state: MainUiState, viewModel: MainViewModel) {
    val tel = state.telemetry
    val snap = tel.snapshot

    val lifecycleOwner = androidx.lifecycle.compose.LocalLifecycleOwner.current
    DisposableEffect(lifecycleOwner, state.pairedDevice?.deviceId) {
        val hasDevice = state.pairedDevice != null
        val observer = androidx.lifecycle.LifecycleEventObserver { _, event ->
            when (event) {
                androidx.lifecycle.Lifecycle.Event.ON_RESUME -> if (hasDevice) {
                    viewModel.startTelemetryPolling()
                    viewModel.loadTelemetryHistory(tel.selectedRange)
                }
                androidx.lifecycle.Lifecycle.Event.ON_PAUSE -> viewModel.stopTelemetryPolling()
                else -> {}
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        if (hasDevice && lifecycleOwner.lifecycle.currentState.isAtLeast(androidx.lifecycle.Lifecycle.State.RESUMED)) {
            viewModel.startTelemetryPolling()
            viewModel.loadTelemetryHistory(tel.selectedRange)
        }
        onDispose {
            lifecycleOwner.lifecycle.removeObserver(observer)
            viewModel.stopTelemetryPolling()
        }
    }

    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        TelemetryStatusBanner(
            errorMessage = tel.errorMessage,
            isOffline = tel.isAgentOffline,
            onRetry = { viewModel.refreshLiveTelemetry(force = true) }
        )

        Surface(
            shape = RoundedCornerShape(14.dp),
            border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline),
            color = MaterialTheme.colorScheme.surface,
            modifier = Modifier.fillMaxWidth()
        ) {
            Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text("System Information", style = MaterialTheme.typography.titleSmall)
                    TextButton(onClick = { viewModel.refreshLiveTelemetry(force = true) }, enabled = !tel.isLoading) {
                        Text(if (tel.isLoading) "Refreshing..." else "Refresh")
                    }
                }
                MetricRow("Computer", snap?.computerName ?: state.pairedDevice?.deviceName ?: "--")
                MetricRow("OS", snap?.windowsVersion ?: state.pairedDevice?.windowsVersion ?: "--")
                MetricRow("Build", snap?.windowsBuild?.ifBlank { "--" } ?: "--")
                MetricRow("CPU", snap?.let { "${it.processorName} (${it.logicalCores} cores${it.cpuMhz?.let { m -> ", $m MHz" } ?: ""})" } ?: "--")
                MetricRow("RAM", snap?.let { "${formatBytes(it.memoryUsedBytes)} / ${formatBytes(it.memoryTotalBytes)} (${it.memoryPressure})" } ?: "--")
                MetricRow("Pagefile", snap?.let { s -> if (s.pagefileTotalBytes != null && s.pagefileUsedBytes != null) "${formatBytes(s.pagefileUsedBytes)} / ${formatBytes(s.pagefileTotalBytes)}" else "--" } ?: "--")
                MetricRow("Uptime", snap?.let { formatUptime(it.uptimeSeconds) } ?: "--")
                MetricRow("Agent", snap?.let { "${it.agentVersion} • ${it.agentHealth}" } ?: state.pairedDevice?.agentVersion ?: "--")
            }
        }

        TelemetryHistoryChartCard(
            points = tel.history,
            selectedRange = tel.selectedRange,
            onSelectRange = { viewModel.loadTelemetryHistory(it) }
        )

        if (snap != null) {
            PerCoreCpuCard(cores = snap.cpuPercent?.let { snap.perCore })
            DiskPartitionsCard(disks = snap.disks)
            NetworkAdaptersCard(
                adapters = snap.adapters,
                downloadRate = snap.downloadBytesPerSec,
                uploadRate = snap.uploadBytesPerSec,
                totalRx = snap.totalReceivedBytes,
                totalTx = snap.totalSentBytes
            )
            TopProcessesCard(
                processes = snap.processes,
                sort = tel.processSort,
                onChangeSort = { viewModel.setTelemetryProcessSort(it) }
            )
        }
    }
}

@Composable
private fun ConnectionStatusScreen(state: MainUiState, viewModel: MainViewModel) {
    Surface(shape = RoundedCornerShape(12.dp), border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline), color = MaterialTheme.colorScheme.surface, modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            MetricRow("Control Plane", state.serverBaseUrl)
            MetricRow("Transport", if (state.isConnected) "Connected" else "Idle")
            MetricRow("Resolution", state.streamResolution)
            MetricRow("Quality", state.connectionQuality)
        }
    }
}

@Composable
private fun SettingsScreen(state: MainUiState, viewModel: MainViewModel, onSaveTheme: (ThemeMode) -> Unit) {
    var showAdvanced by remember { mutableStateOf(false) }
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        SettingsRow(Icons.Default.CheckCircle, "Connection", if (state.isConnected) "Connected to control plane" else "Not connected")
        SettingsRow(Icons.Default.Security, "App Security", "ECDSA P-256 & Android Keystore")
        SettingsRow(Icons.Default.Speed, "Diagnostics", "Network & connection test") {
            viewModel.navigateTo(DroidDeskScreen.ConnectionStatus)
        }
        SettingsRow(Icons.Default.Info, "About", "Version 2.0.0")

        Surface(shape = RoundedCornerShape(12.dp), border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline), color = MaterialTheme.colorScheme.surface, modifier = Modifier.fillMaxWidth()) {
            Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    Icon(Icons.Default.Palette, contentDescription = null, tint = CobaltBlue)
                    Text("Appearance", style = MaterialTheme.typography.titleMedium)
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    ThemeMode.entries.forEach { mode ->
                        if (state.themeMode == mode) {
                            Button(onClick = { onSaveTheme(mode) }, shape = RoundedCornerShape(8.dp)) { Text(mode.name) }
                        } else {
                            OutlinedButton(onClick = { onSaveTheme(mode) }, shape = RoundedCornerShape(8.dp)) { Text(mode.name) }
                        }
                    }
                }
            }
        }

        OutlinedButton(onClick = { showAdvanced = !showAdvanced }, shape = RoundedCornerShape(10.dp)) {
            Text(if (showAdvanced) "Hide Advanced Settings" else "Show Advanced Settings")
        }
        if (showAdvanced) {
            OutlinedTextField(value = state.serverBaseUrl, onValueChange = { viewModel.updateServerUrl(it) }, label = { Text("Control Plane URL (HTTPS)") }, modifier = Modifier.fillMaxWidth())
        }
    }
}

@Composable
private fun SettingsRow(icon: ImageVector, title: String, subtitle: String, onClick: () -> Unit = {}) {
    Surface(shape = RoundedCornerShape(12.dp), border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline), color = MaterialTheme.colorScheme.surface, modifier = Modifier.fillMaxWidth().clickable(onClick = onClick)) {
        Row(modifier = Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Icon(icon, contentDescription = null, tint = CobaltBlue)
            Column(modifier = Modifier.weight(1f)) {
                Text(title, style = MaterialTheme.typography.titleMedium)
                Text(subtitle, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Icon(Icons.Default.ChevronRight, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun RemoteDesktopViewerScreen(state: MainUiState, viewModel: MainViewModel) {
    val context = LocalContext.current
    var receivedFrames by remember { mutableStateOf(0L) }
    var videoDims by remember { mutableStateOf(state.streamResolution) }

    val webRtcClient = remember {
        AndroidWebRtcClient(
            context = context,
            onLocalIceCandidate = { ice -> viewModel.sendLocalIceCandidate(ice) },
            onConnectionStateChanged = { viewModel.onWebRtcConnectionStateChanged(it) },
            onDataChannelStateChanged = { viewModel.onDataChannelStateChanged(it) },
            onVideoFrameStats = { count, w, h ->
                receivedFrames = count
                if (w > 0 && h > 0) {
                    videoDims = "${w}x${h}"
                }
            }
        )
    }
    LaunchedEffect(webRtcClient) {
        viewModel.attachWebRtcClient(webRtcClient)
    }

    DisposableEffect(Unit) {
        onDispose {
            viewModel.releaseAllActiveInputs(sendOverChannel = true)
            webRtcClient.dispose()
        }
    }

    var viewSize by remember { mutableStateOf(IntSize.Zero) }
    var scrollMode by remember { mutableStateOf(false) }
    var showKeyboardBar by remember { mutableStateOf(false) }
    val (videoWidth, videoHeight) = remember(state.streamResolution) {
        RemoteInputCoordinateMapper.parseResolution(state.streamResolution)
    }

    fun mapOffset(offset: androidx.compose.ui.geometry.Offset): RemoteInputCoordinateMapper.NormalizedPoint? =
        RemoteInputCoordinateMapper.mapToNormalized(
            touchX = offset.x,
            touchY = offset.y,
            viewWidth = viewSize.width.toFloat(),
            viewHeight = viewSize.height.toFloat(),
            videoWidth = videoWidth,
            videoHeight = videoHeight
        )

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(DarkNavy950)
            .onSizeChanged { viewSize = it }
            .pointerInput(viewSize, videoWidth, videoHeight) {
                detectTapGestures(
                    onTap = { offset -> mapOffset(offset)?.let { viewModel.sendMouseTap(it.x, it.y, isRightClick = false) } },
                    onDoubleTap = { offset -> mapOffset(offset)?.let { viewModel.sendMouseDoubleTap(it.x, it.y) } },
                    onLongPress = { offset -> mapOffset(offset)?.let { viewModel.sendMouseTap(it.x, it.y, isRightClick = true) } }
                )
            }
            .pointerInput(viewSize, videoWidth, videoHeight, scrollMode) {
                var lastDragPoint: RemoteInputCoordinateMapper.NormalizedPoint? = null
                detectDragGestures(
                    onDragStart = { offset ->
                        if (!scrollMode) {
                            mapOffset(offset)?.let {
                                lastDragPoint = it
                                viewModel.sendMouseDown(it.x, it.y)
                            }
                        }
                    },
                    onDrag = { change, dragAmount ->
                        change.consume()
                        val pt = mapOffset(change.position) ?: return@detectDragGestures
                        lastDragPoint = pt
                        if (scrollMode) {
                            val deltaY = (-dragAmount.y * 3f).toInt().coerceIn(-1200, 1200)
                            if (deltaY != 0) {
                                viewModel.sendScroll(pt.x, pt.y, deltaY)
                            }
                        } else {
                            viewModel.sendMouseMove(pt.x, pt.y)
                        }
                    },
                    onDragEnd = {
                        if (!scrollMode) {
                            lastDragPoint?.let { viewModel.sendMouseUp(it.x, it.y) }
                        }
                        lastDragPoint = null
                    },
                    onDragCancel = {
                        if (!scrollMode) {
                            lastDragPoint?.let { viewModel.sendMouseUp(it.x, it.y) }
                        }
                        lastDragPoint = null
                    }
                )
            }
    ) {
        AndroidView(
            factory = { ctx ->
                SurfaceViewRenderer(ctx).apply {
                    setEnableHardwareScaler(true)
                    webRtcClient.attachRenderer(this)
                }
            },
            modifier = Modifier.fillMaxSize()
        )

        // Top status pill — green ONLY when PeerConnection is Connected AND real video frames have arrived.
        val isLiveVideo = state.connectionState == RemoteConnectionState.Connected && receivedFrames > 0L
        val statusColor = when {
            isLiveVideo -> StatusOnline
            state.connectionState == RemoteConnectionState.Failed || state.connectionState == RemoteConnectionState.Disconnected -> StatusError
            else -> androidx.compose.ui.graphics.Color(0xFFF59E0B) // Amber negotiating / waiting for video
        }
        val statusLabel = when {
            isLiveVideo -> "Live • $videoDims • ${receivedFrames}f"
            state.connectionState == RemoteConnectionState.Connected -> "Connected • Waiting for video..."
            state.connectionState == RemoteConnectionState.Negotiating -> "Negotiating WebRTC..."
            state.connectionState == RemoteConnectionState.ConnectingToAgent -> "Connecting to PC..."
            state.connectionState == RemoteConnectionState.RequestingSession -> "Starting session..."
            state.connectionState == RemoteConnectionState.Failed -> "Connection failed"
            else -> "Disconnected"
        }
        Surface(
            shape = RoundedCornerShape(10.dp),
            color = DarkNavy950.copy(alpha = 0.85f),
            modifier = Modifier.align(Alignment.TopCenter).padding(top = 16.dp)
        ) {
            Row(modifier = Modifier.padding(horizontal = 14.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Box(modifier = Modifier.size(8.dp).clip(CircleShape).background(statusColor))
                Text(statusLabel, style = MaterialTheme.typography.labelMedium, color = PureWhite)
            }
        }

        if (showKeyboardBar) {
            Surface(
                shape = RoundedCornerShape(12.dp),
                color = DarkNavy950.copy(alpha = 0.92f),
                modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = 84.dp, start = 16.dp, end = 16.dp)
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    val quickKeys = listOf("Esc" to 0x1B, "Tab" to 0x09, "Enter" to 0x0D, "Bksp" to 0x08, "Win" to 0x5B)
                    quickKeys.forEach { (label, vk) ->
                        TextButton(onClick = {
                            viewModel.sendKeyInput(vk, true)
                            viewModel.sendKeyInput(vk, false)
                        }) {
                            Text(label, color = PureWhite, style = MaterialTheme.typography.labelMedium)
                        }
                    }
                }
            }
        }

        // Bottom floating control bar
        Surface(
            shape = RoundedCornerShape(16.dp),
            color = DarkNavy950.copy(alpha = 0.9f),
            modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = 20.dp, start = 16.dp, end = 16.dp)
        ) {
            Row(modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                IconButton(onClick = { scrollMode = !scrollMode }) {
                    Icon(Icons.Default.Mouse, contentDescription = if (scrollMode) "Scroll Mode" else "Mouse Mode", tint = if (scrollMode) StatusOnline else PureWhite)
                }
                IconButton(onClick = { showKeyboardBar = !showKeyboardBar }) {
                    Icon(Icons.Default.Keyboard, contentDescription = "Keyboard", tint = if (showKeyboardBar) StatusOnline else PureWhite)
                }
                IconButton(onClick = {}) { Icon(Icons.Default.Computer, contentDescription = "Display", tint = PureWhite) }
                IconButton(onClick = {}) { Icon(Icons.Default.MoreHoriz, contentDescription = "More", tint = PureWhite) }
                Button(
                    onClick = { viewModel.disconnectRemoteSession() },
                    colors = ButtonDefaults.buttonColors(containerColor = StatusError),
                    shape = RoundedCornerShape(12.dp)
                ) {
                    Icon(Icons.Default.CallEnd, contentDescription = "Disconnect", tint = PureWhite)
                }
            }
        }
    }
}
