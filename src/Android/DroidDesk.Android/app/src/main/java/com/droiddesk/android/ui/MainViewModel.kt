package com.droiddesk.android.ui

import android.content.SharedPreferences
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.droiddesk.android.network.CommandProfileUiModel
import com.droiddesk.android.network.CommandResultUiModel
import com.droiddesk.android.network.ControlPlaneSignalRClient
import com.droiddesk.android.network.DeviceStatusUiModel
import com.droiddesk.android.network.PowerResultUiModel
import com.droiddesk.android.network.TelemetryHistoryPointUiModel
import com.droiddesk.android.network.TelemetrySnapshotUiModel
import com.droiddesk.android.webrtc.AndroidWebRtcClient
import org.json.JSONObject
import org.webrtc.IceCandidate
import org.webrtc.PeerConnection
import com.droiddesk.android.network.DroidDeskApiClient
import com.droiddesk.android.network.FileTransferProgress
import com.droiddesk.android.network.RemoteFileEntry
import com.droiddesk.android.network.RemoteFilePathUtils
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.withContext
import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest
import com.droiddesk.android.pairing.QrBootstrapParser
import com.droiddesk.android.pairing.QrPairingBootstrap
import com.droiddesk.android.security.AndroidKeystoreIdentityManager
import com.droiddesk.android.ui.theme.ThemeMode
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

enum class DroidDeskScreen {
    Splash,
    Onboarding,
    WelcomePairing,
    PairingMethod,
    QrScanner,
    ManualPairing,
    PairingConfirmation,
    DeviceDashboard,
    DeviceDetails,
    ConnectionStatus,
    Settings,
    RemoteDesktopViewer,
    FileManager,
    CommandCenter,
    PowerControls
}

enum class RemoteConnectionState {
    Initializing,
    RequestingSession,
    ConnectingToAgent,
    Negotiating,
    Connected,
    Reconnecting,
    Failed,
    Disconnected
}

data class CommandCenterUiState(
    val profiles: List<CommandProfileUiModel> = emptyList(),
    val isLoadingProfiles: Boolean = false,
    val runningCommandKey: String? = null,
    val runningCommandId: String? = null,
    val isCancelling: Boolean = false,
    val lastResult: CommandResultUiModel? = null,
    val errorMessage: String? = null
)

data class FileManagerUiState(
    val roots: List<String> = emptyList(),
    val activeRootAlias: String = "",
    val currentRelativePath: String = "",
    val entries: List<RemoteFileEntry> = emptyList(),
    val isLoading: Boolean = false,
    val errorMessage: String? = null,
    val statusMessage: String? = null,
    val maxUploadBytes: Long = 100L * 1024L * 1024L,
    val chunkSizeBytes: Int = 64 * 1024,
    val activeTransfer: FileTransferProgress? = null
)

data class TelemetryUiState(
    val snapshot: TelemetrySnapshotUiModel? = null,
    val history: List<TelemetryHistoryPointUiModel> = emptyList(),
    val selectedRange: String = "15m",
    val processSort: String = "memory",
    val autoRefreshIntervalMs: Long = 5_000L,
    val lastSuccessUtc: String? = null,
    val isPollingActive: Boolean = false,
    val isLoading: Boolean = false,
    val isAgentOffline: Boolean = false,
    val errorMessage: String? = null
)

data class PowerUiState(
    val isBusy: Boolean = false,
    val activeAction: String? = null,
    val scheduledAction: String? = null,
    val countdownSeconds: Int? = null,
    val lastResult: PowerResultUiModel? = null,
    val errorMessage: String? = null
)

data class MainUiState(
    val currentScreen: DroidDeskScreen = DroidDeskScreen.Splash,
    val themeMode: ThemeMode = ThemeMode.System,
    val hasCompletedOnboarding: Boolean = false,
    val isLoading: Boolean = false,
    val errorMessage: String? = null,
    val serverBaseUrl: String = "https://10.0.2.2:5001",
    val androidDeviceId: String? = null,
    val pendingBootstrap: QrPairingBootstrap? = null,
    val pairedDevice: DeviceStatusUiModel? = null,
    val isConnected: Boolean = false,
    val activeSessionId: String? = null,
    val connectionState: RemoteConnectionState = RemoteConnectionState.Disconnected,
    val streamResolution: String = "1280x720",
    val connectionQuality: String = "Good",
    val isReconnecting: Boolean = false,
    val fileManager: FileManagerUiState = FileManagerUiState(),
    val commandCenter: CommandCenterUiState = CommandCenterUiState(),
    val telemetry: TelemetryUiState = TelemetryUiState(),
    val power: PowerUiState = PowerUiState()
)

class MainViewModel : ViewModel() {
    private var prefs: SharedPreferences? = null
    private val signalRClient = ControlPlaneSignalRClient()
    private var webRtcClient: AndroidWebRtcClient? = null
    private val pendingIceCandidates = mutableListOf<IceCandidate>()
    private var isRemoteDescriptionSet = false
    private var activeTransferJob: Job? = null
    private var activeTelemetryJob: Job? = null
    private var telemetryPollingJob: Job? = null

    fun startTelemetryPolling() {
        if (telemetryPollingJob?.isActive == true) return
        val interval = _uiState.value.telemetry.autoRefreshIntervalMs.coerceAtLeast(3_000L)
        _uiState.update { it.copy(telemetry = it.telemetry.copy(isPollingActive = true)) }
        telemetryPollingJob = viewModelScope.launch {
            while (true) {
                refreshLiveTelemetry(force = false)
                kotlinx.coroutines.delay(interval)
            }
        }
    }

    fun stopTelemetryPolling() {
        telemetryPollingJob?.cancel()
        telemetryPollingJob = null
        _uiState.update { it.copy(telemetry = it.telemetry.copy(isPollingActive = false)) }
    }

    fun setTelemetryProcessSort(sort: String) {
        val safe = if (sort == "cpu") "cpu" else "memory"
        _uiState.update { it.copy(telemetry = it.telemetry.copy(processSort = safe)) }
        refreshLiveTelemetry(force = true)
    }

    fun refreshLiveTelemetry(force: Boolean = false) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val device = state.pairedDevice ?: return
        if (!force && state.telemetry.isLoading) return
        activeTelemetryJob?.cancel()
        val sort = state.telemetry.processSort
        _uiState.update { it.copy(telemetry = it.telemetry.copy(isLoading = true, errorMessage = null)) }
        activeTelemetryJob = viewModelScope.launch {
            val api = DroidDeskApiClient(AndroidKeystoreIdentityManager())
            api.getLiveTelemetry(state.serverBaseUrl, androidId, device.deviceId, sort)
                .onSuccess { snap ->
                    _uiState.update {
                        it.copy(
                            pairedDevice = it.pairedDevice?.copy(
                                isOnline = true,
                                cpuUsagePercent = snap.cpuPercent ?: it.pairedDevice.cpuUsagePercent,
                                ramUsagePercent = snap.memoryPercent,
                                diskUsagePercent = snap.disks.firstOrNull()?.usagePercent ?: it.pairedDevice.diskUsagePercent,
                                lastHeartbeatUtc = snap.capturedAtUtc
                            ),
                            telemetry = it.telemetry.copy(
                                snapshot = snap,
                                lastSuccessUtc = snap.capturedAtUtc,
                                isLoading = false,
                                isAgentOffline = false,
                                errorMessage = null
                            )
                        )
                    }
                    loadTelemetryHistory(state.telemetry.selectedRange)
                }
                .onFailure { err ->
                    val msg = err.message ?: "Unable to fetch live telemetry."
                    val offline = msg.contains("offline", ignoreCase = true) ||
                        msg.contains("503") ||
                        msg.contains("not connected", ignoreCase = true)
                    _uiState.update {
                        it.copy(
                            pairedDevice = if (offline) it.pairedDevice?.copy(isOnline = false) else it.pairedDevice,
                            telemetry = it.telemetry.copy(
                                isLoading = false,
                                isAgentOffline = offline,
                                errorMessage = msg
                            )
                        )
                    }
                }
        }
    }

    fun loadTelemetryHistory(range: String = _uiState.value.telemetry.selectedRange) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val device = state.pairedDevice ?: return
        val safeRange = when (range) {
            "1h", "24h" -> range
            else -> "15m"
        }
        _uiState.update { it.copy(telemetry = it.telemetry.copy(selectedRange = safeRange)) }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .getTelemetryHistory(state.serverBaseUrl, androidId, device.deviceId, safeRange)
                .onSuccess { pts ->
                    _uiState.update { it.copy(telemetry = it.telemetry.copy(history = pts)) }
                }
        }
    }

    fun clearFileMessages() {
        _uiState.update {
            it.copy(fileManager = it.fileManager.copy(errorMessage = null, statusMessage = null))
        }
    }

    fun loadFileRoots() {
        val state = _uiState.value
        val androidId = state.androidDeviceId
        val targetId = state.pairedDevice?.deviceId
        if (androidId.isNullOrBlank() || targetId.isNullOrBlank()) {
            _uiState.update {
                it.copy(fileManager = it.fileManager.copy(isLoading = false, errorMessage = "Pair a Windows PC before browsing files."))
            }
            return
        }
        _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = true, errorMessage = null)) }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .listFileRoots(state.serverBaseUrl, androidId, targetId)
                .onSuccess { rootsInfo ->
                    val selectedRoot = rootsInfo.roots.firstOrNull { it == state.fileManager.activeRootAlias }
                        ?: rootsInfo.roots.firstOrNull().orEmpty()
                    _uiState.update {
                        it.copy(
                            fileManager = it.fileManager.copy(
                                roots = rootsInfo.roots,
                                activeRootAlias = selectedRoot,
                                maxUploadBytes = rootsInfo.maxUploadBytes,
                                chunkSizeBytes = rootsInfo.chunkSizeBytes,
                                isLoading = false,
                                errorMessage = if (rootsInfo.roots.isEmpty()) "No permitted shared folders are configured on the PC." else null
                            )
                        )
                    }
                    if (selectedRoot.isNotBlank()) {
                        openFileDirectory(selectedRoot, state.fileManager.currentRelativePath)
                    }
                }
                .onFailure { err ->
                    _uiState.update {
                        it.copy(fileManager = it.fileManager.copy(isLoading = false, errorMessage = err.message ?: "Unable to load shared folders."))
                    }
                }
        }
    }

    fun openFileDirectory(rootAlias: String, relativePath: String) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val targetId = state.pairedDevice?.deviceId ?: return
        _uiState.update {
            it.copy(
                fileManager = it.fileManager.copy(
                    activeRootAlias = rootAlias,
                    currentRelativePath = relativePath,
                    isLoading = true,
                    errorMessage = null
                )
            )
        }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .listRemoteFiles(state.serverBaseUrl, androidId, targetId, rootAlias, relativePath, state.activeSessionId)
                .onSuccess { listing ->
                    _uiState.update {
                        it.copy(
                            fileManager = it.fileManager.copy(
                                activeRootAlias = listing.rootAlias,
                                currentRelativePath = listing.relativePath,
                                entries = listing.entries,
                                isLoading = false,
                                errorMessage = null
                            )
                        )
                    }
                }
                .onFailure { err ->
                    _uiState.update {
                        it.copy(fileManager = it.fileManager.copy(isLoading = false, errorMessage = err.message ?: "Unable to open folder."))
                    }
                }
        }
    }

    fun navigateUpDirectory() {
        val fm = _uiState.value.fileManager
        if (fm.activeRootAlias.isBlank() || fm.currentRelativePath.isBlank()) return
        openFileDirectory(fm.activeRootAlias, RemoteFilePathUtils.parentRelativePath(fm.currentRelativePath))
    }

    fun refreshCurrentDirectory() {
        val fm = _uiState.value.fileManager
        if (fm.activeRootAlias.isBlank()) {
            loadFileRoots()
        } else {
            openFileDirectory(fm.activeRootAlias, fm.currentRelativePath)
        }
    }

    fun createFolder(name: String) {
        val trimmed = name.trim()
        if (!RemoteFilePathUtils.isValidEntryName(trimmed)) {
            _uiState.update { it.copy(fileManager = it.fileManager.copy(errorMessage = "Please enter a valid folder name.")) }
            return
        }
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val targetId = state.pairedDevice?.deviceId ?: return
        val fm = state.fileManager
        val targetPath = RemoteFilePathUtils.childRelativePath(fm.currentRelativePath, trimmed)
        _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = true, errorMessage = null, statusMessage = null)) }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .createRemoteDirectory(state.serverBaseUrl, androidId, targetId, fm.activeRootAlias, targetPath, state.activeSessionId)
                .onSuccess {
                    _uiState.update { it.copy(fileManager = it.fileManager.copy(statusMessage = "Folder \"$trimmed\" created.")) }
                    openFileDirectory(fm.activeRootAlias, fm.currentRelativePath)
                }
                .onFailure { err ->
                    _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = false, errorMessage = err.message ?: "Could not create folder.")) }
                }
        }
    }

    fun renameEntry(entry: RemoteFileEntry, newName: String) {
        val trimmed = newName.trim()
        if (!RemoteFilePathUtils.isValidEntryName(trimmed)) {
            _uiState.update { it.copy(fileManager = it.fileManager.copy(errorMessage = "Please enter a valid name.")) }
            return
        }
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val targetId = state.pairedDevice?.deviceId ?: return
        val fm = state.fileManager
        _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = true, errorMessage = null, statusMessage = null)) }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .renameRemoteEntry(state.serverBaseUrl, androidId, targetId, fm.activeRootAlias, entry.relativePath, trimmed, false, state.activeSessionId)
                .onSuccess {
                    _uiState.update { it.copy(fileManager = it.fileManager.copy(statusMessage = "Renamed to \"$trimmed\".")) }
                    openFileDirectory(fm.activeRootAlias, fm.currentRelativePath)
                }
                .onFailure { err ->
                    _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = false, errorMessage = err.message ?: "Could not rename item.")) }
                }
        }
    }

    fun deleteEntry(entry: RemoteFileEntry) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val targetId = state.pairedDevice?.deviceId ?: return
        val fm = state.fileManager
        _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = true, errorMessage = null, statusMessage = null)) }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .deleteRemoteEntry(state.serverBaseUrl, androidId, targetId, fm.activeRootAlias, entry.relativePath, entry.isDirectory, state.activeSessionId)
                .onSuccess {
                    _uiState.update { it.copy(fileManager = it.fileManager.copy(statusMessage = "Deleted \"${entry.name}\".")) }
                    openFileDirectory(fm.activeRootAlias, fm.currentRelativePath)
                }
                .onFailure { err ->
                    _uiState.update { it.copy(fileManager = it.fileManager.copy(isLoading = false, errorMessage = err.message ?: "Could not delete item.")) }
                }
        }
    }

    fun uploadFile(fileName: String, contentLength: Long, openStream: () -> InputStream, overwrite: Boolean = true) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val targetId = state.pairedDevice?.deviceId ?: return
        val fm = state.fileManager
        if (!RemoteFilePathUtils.isValidEntryName(fileName)) {
            _uiState.update { it.copy(fileManager = it.fileManager.copy(errorMessage = "Selected file name is not valid.")) }
            return
        }
        if (contentLength > fm.maxUploadBytes) {
            _uiState.update {
                it.copy(fileManager = it.fileManager.copy(errorMessage = "File exceeds max size of ${RemoteFilePathUtils.formatFileSize(fm.maxUploadBytes)}."))
            }
            return
        }

        val targetPath = RemoteFilePathUtils.childRelativePath(fm.currentRelativePath, fileName)
        activeTransferJob?.cancel()
        activeTransferJob = viewModelScope.launch {
            _uiState.update {
                it.copy(
                    fileManager = it.fileManager.copy(
                        errorMessage = null,
                        statusMessage = null,
                        activeTransfer = FileTransferProgress(fileName, isUpload = true, bytesTransferred = 0L, totalBytes = contentLength)
                    )
                )
            }
            try {
                val (sha256, measuredSize) = withContext(Dispatchers.IO) {
                    val digest = MessageDigest.getInstance("SHA-256")
                    val buf = ByteArray(fm.chunkSizeBytes.coerceIn(4096, 256 * 1024))
                    var total = 0L
                    openStream().use { input ->
                        while (true) {
                            val read = input.read(buf)
                            if (read <= 0) break
                            digest.update(buf, 0, read)
                            total += read
                        }
                    }
                    digest.digest().joinToString("") { "%02x".format(it) } to total
                }
                if (measuredSize > fm.maxUploadBytes) {
                    _uiState.update {
                        it.copy(fileManager = it.fileManager.copy(activeTransfer = null, errorMessage = "File exceeds max upload size."))
                    }
                    return@launch
                }

                DroidDeskApiClient(AndroidKeystoreIdentityManager())
                    .uploadRemoteFile(
                        baseUrl = state.serverBaseUrl,
                        androidDeviceId = androidId,
                        targetDeviceId = targetId,
                        rootAlias = fm.activeRootAlias,
                        relativePath = targetPath,
                        overwrite = overwrite,
                        contentLength = measuredSize,
                        sha256Hex = sha256,
                        openStream = openStream,
                        chunkSizeBytes = fm.chunkSizeBytes,
                        sessionId = state.activeSessionId,
                        onProgress = { sent, total ->
                            _uiState.update {
                                it.copy(
                                    fileManager = it.fileManager.copy(
                                        activeTransfer = FileTransferProgress(fileName, isUpload = true, bytesTransferred = sent, totalBytes = total)
                                    )
                                )
                            }
                        }
                    )
                    .onSuccess { res ->
                        _uiState.update {
                            it.copy(
                                fileManager = it.fileManager.copy(
                                    activeTransfer = null,
                                    statusMessage = "Uploaded \"$fileName\" (${RemoteFilePathUtils.formatFileSize(res.sizeBytes)})."
                                )
                            )
                        }
                        openFileDirectory(fm.activeRootAlias, fm.currentRelativePath)
                    }
                    .onFailure { err ->
                        _uiState.update {
                            it.copy(
                                fileManager = it.fileManager.copy(
                                    activeTransfer = null,
                                    errorMessage = err.message ?: "Upload failed."
                                )
                            )
                        }
                    }
            } catch (_: CancellationException) {
                _uiState.update {
                    it.copy(fileManager = it.fileManager.copy(activeTransfer = null, statusMessage = "Upload cancelled."))
                }
            } catch (err: Exception) {
                _uiState.update {
                    it.copy(fileManager = it.fileManager.copy(activeTransfer = null, errorMessage = err.message ?: "Upload failed."))
                }
            }
        }
    }

    fun downloadFile(entry: RemoteFileEntry, outputStream: OutputStream) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val targetId = state.pairedDevice?.deviceId ?: return
        val fm = state.fileManager
        activeTransferJob?.cancel()
        activeTransferJob = viewModelScope.launch {
            _uiState.update {
                it.copy(
                    fileManager = it.fileManager.copy(
                        errorMessage = null,
                        statusMessage = null,
                        activeTransfer = FileTransferProgress(entry.name, isUpload = false, bytesTransferred = 0L, totalBytes = entry.sizeBytes)
                    )
                )
            }
            try {
                DroidDeskApiClient(AndroidKeystoreIdentityManager())
                    .downloadRemoteFile(
                        baseUrl = state.serverBaseUrl,
                        androidDeviceId = androidId,
                        targetDeviceId = targetId,
                        rootAlias = fm.activeRootAlias,
                        relativePath = entry.relativePath,
                        outputStream = outputStream,
                        chunkSizeBytes = fm.chunkSizeBytes,
                        sessionId = state.activeSessionId,
                        onProgress = { received, total ->
                            _uiState.update {
                                it.copy(
                                    fileManager = it.fileManager.copy(
                                        activeTransfer = FileTransferProgress(entry.name, isUpload = false, bytesTransferred = received, totalBytes = total)
                                    )
                                )
                            }
                        }
                    )
                    .onSuccess { res ->
                        _uiState.update {
                            it.copy(
                                fileManager = it.fileManager.copy(
                                    activeTransfer = null,
                                    statusMessage = "Downloaded \"${entry.name}\" (${RemoteFilePathUtils.formatFileSize(res.sizeBytes)})."
                                )
                            )
                        }
                    }
                    .onFailure { err ->
                        _uiState.update {
                            it.copy(
                                fileManager = it.fileManager.copy(
                                    activeTransfer = null,
                                    errorMessage = err.message ?: "Download failed."
                                )
                            )
                        }
                    }
            } catch (_: CancellationException) {
                _uiState.update {
                    it.copy(fileManager = it.fileManager.copy(activeTransfer = null, statusMessage = "Download cancelled."))
                }
            }
        }
    }

    fun cancelActiveTransfer() {
        activeTransferJob?.cancel()
        activeTransferJob = null
        _uiState.update {
            it.copy(fileManager = it.fileManager.copy(activeTransfer = null, statusMessage = "Transfer cancelled."))
        }
    }
    private val _uiState = MutableStateFlow(MainUiState())
    val uiState: StateFlow<MainUiState> = _uiState.asStateFlow()

    fun initPrefs(sharedPreferences: SharedPreferences) {
        prefs = sharedPreferences
        val savedId = sharedPreferences.getString("android_device_id", null)
        val savedTargetId = sharedPreferences.getString("paired_target_device_id", null)
        val savedTargetName = sharedPreferences.getString("paired_target_device_name", null)
        val savedServerUrl = sharedPreferences.getString("server_base_url", null)
        _uiState.update { state ->
            state.copy(
                androidDeviceId = savedId ?: state.androidDeviceId,
                serverBaseUrl = savedServerUrl ?: state.serverBaseUrl,
                pairedDevice = if (!savedTargetId.isNullOrBlank()) {
                    DeviceStatusUiModel(
                        deviceId = savedTargetId,
                        deviceName = savedTargetName ?: "Windows Workstation",
                        isOnline = true,
                        cpuUsagePercent = 0.0,
                        ramUsagePercent = 0.0,
                        diskUsagePercent = 0.0,
                        windowsVersion = "Windows 11",
                        agentVersion = "0.1.0",
                        lastHeartbeatUtc = "Restoring..."
                    )
                } else state.pairedDevice,
                isConnected = !savedTargetId.isNullOrBlank()
            )
        }
        if (!savedId.isNullOrBlank() && !savedTargetId.isNullOrBlank()) {
            refreshDeviceStatus()
        }
    }

    fun setThemeMode(mode: ThemeMode) {
        _uiState.update { it.copy(themeMode = mode) }
    }

    fun completeOnboarding() {
        _uiState.update {
            it.copy(
                hasCompletedOnboarding = true,
                currentScreen = DroidDeskScreen.WelcomePairing
            )
        }
    }

    fun finishSplash(hasCompletedOnboarding: Boolean) {
        _uiState.update {
            val nextScreen = when {
                it.pairedDevice != null -> DroidDeskScreen.DeviceDashboard
                hasCompletedOnboarding -> DroidDeskScreen.WelcomePairing
                else -> DroidDeskScreen.Onboarding
            }
            it.copy(
                hasCompletedOnboarding = hasCompletedOnboarding,
                currentScreen = nextScreen
            )
        }
    }

    fun navigateTo(screen: DroidDeskScreen) {
        _uiState.update { it.copy(currentScreen = screen, errorMessage = null) }
    }

    fun onQrScanned(rawJson: String) {
        QrBootstrapParser.parse(rawJson)
            .onSuccess { bootstrap ->
                _uiState.update {
                    it.copy(
                        pendingBootstrap = bootstrap,
                        serverBaseUrl = bootstrap.serverBaseUrl,
                        currentScreen = DroidDeskScreen.PairingConfirmation,
                        errorMessage = null
                    )
                }
            }
            .onFailure { err ->
                _uiState.update { it.copy(errorMessage = err.message ?: "Invalid QR payload") }
            }
    }

    fun onManualCodeSubmitted(code: String, serverUrl: String) {
        val cleanCode = code.filter { it.isDigit() }
        if (cleanCode.length != 6) {
            _uiState.update {
                it.copy(errorMessage = "Enter the 6-digit pairing code shown in DroidDesk Windows Companion.")
            }
            return
        }
        val cleanUrl = serverUrl.trim().ifBlank { _uiState.value.serverBaseUrl }
        _uiState.update { it.copy(serverBaseUrl = cleanUrl, isLoading = true, errorMessage = null) }
        viewModelScope.launch {
            val result = DroidDeskApiClient(AndroidKeystoreIdentityManager()).resolvePairingCode(cleanUrl, cleanCode)
            result.onSuccess { bootstrap ->
                _uiState.update {
                    it.copy(
                        isLoading = false,
                        pendingBootstrap = bootstrap,
                        currentScreen = DroidDeskScreen.PairingConfirmation,
                        errorMessage = null
                    )
                }
                refreshDeviceStatus()
            }.onFailure { err ->
                _uiState.update {
                    it.copy(
                        isLoading = false,
                        errorMessage = err.message ?: "Invalid or expired pairing code."
                    )
                }
            }
        }
    }

    private var activeCommandJob: Job? = null

    fun clearCommandMessages() {
        _uiState.update { it.copy(commandCenter = it.commandCenter.copy(errorMessage = null)) }
    }

    fun loadCommandProfiles() {
        val state = _uiState.value
        val androidId = state.androidDeviceId
        val targetId = state.pairedDevice?.deviceId
        if (androidId.isNullOrBlank() || targetId.isNullOrBlank()) {
            _uiState.update { it.copy(commandCenter = it.commandCenter.copy(errorMessage = "Pair a Windows PC first.")) }
            return
        }
        _uiState.update { it.copy(commandCenter = it.commandCenter.copy(isLoadingProfiles = true, errorMessage = null)) }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .listCommandProfiles(state.serverBaseUrl, androidId, targetId)
                .onSuccess { list ->
                    _uiState.update { it.copy(commandCenter = it.commandCenter.copy(profiles = list, isLoadingProfiles = false)) }
                }
                .onFailure { err ->
                    _uiState.update {
                        it.copy(commandCenter = it.commandCenter.copy(isLoadingProfiles = false, errorMessage = err.message ?: "Unable to load command profiles."))
                    }
                }
        }
    }

    fun runRemoteCommand(commandKey: String) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val device = state.pairedDevice ?: return
        if (state.commandCenter.runningCommandKey != null) return
        val baseUrl = state.serverBaseUrl
        activeCommandJob?.cancel()
        _uiState.update {
            it.copy(
                commandCenter = it.commandCenter.copy(
                    runningCommandKey = commandKey,
                    runningCommandId = null,
                    isCancelling = false,
                    errorMessage = null
                )
            )
        }
        activeCommandJob = viewModelScope.launch {
            val api = DroidDeskApiClient(AndroidKeystoreIdentityManager())
            val startResult = api.executeAllowlistedCommand(
                baseUrl,
                androidId,
                device.deviceId,
                commandKey,
                state.activeSessionId
            )
            val initial = startResult.getOrElse { err ->
                _uiState.update {
                    it.copy(
                        commandCenter = it.commandCenter.copy(
                            runningCommandKey = null,
                            runningCommandId = null,
                            isCancelling = false,
                            errorMessage = err.message ?: "Command failed."
                        )
                    )
                }
                return@launch
            }

            if (initial.state != "Queued" && initial.state != "Running") {
                _uiState.update {
                    it.copy(
                        commandCenter = it.commandCenter.copy(
                            runningCommandKey = null,
                            runningCommandId = null,
                            isCancelling = false,
                            lastResult = initial,
                            errorMessage = if (initial.state == "Rejected") initial.standardError ?: "Command rejected." else null
                        )
                    )
                }
                return@launch
            }

            _uiState.update {
                it.copy(
                    commandCenter = it.commandCenter.copy(
                        runningCommandKey = commandKey,
                        runningCommandId = initial.commandId
                    )
                )
            }

            var current = initial
            var polls = 0
            while ((current.state == "Queued" || current.state == "Running") && polls < 120) {
                kotlinx.coroutines.delay(300L)
                polls++
                val poll = api.getRemoteCommandStatus(baseUrl, androidId, device.deviceId, initial.commandId)
                poll.onSuccess { updated ->
                    current = updated
                }.onFailure { err ->
                    _uiState.update {
                        it.copy(
                            commandCenter = it.commandCenter.copy(
                                runningCommandKey = null,
                                runningCommandId = null,
                                isCancelling = false,
                                errorMessage = err.message ?: "Lost contact while monitoring command."
                            )
                        )
                    }
                    return@launch
                }
            }

            _uiState.update {
                it.copy(
                    commandCenter = it.commandCenter.copy(
                        runningCommandKey = null,
                        runningCommandId = null,
                        isCancelling = false,
                        lastResult = current,
                        errorMessage = if (current.state == "Rejected") current.standardError ?: "Command rejected." else null
                    )
                )
            }
        }
    }

    fun cancelActiveCommand() {
        val cc = _uiState.value.commandCenter
        val cmdId = cc.runningCommandId
        if (cc.isCancelling) return
        val state = _uiState.value
        val androidId = state.androidDeviceId
        val deviceId = state.pairedDevice?.deviceId
        if (cmdId.isNullOrBlank() || androidId.isNullOrBlank() || deviceId.isNullOrBlank()) {
            activeCommandJob?.cancel()
            activeCommandJob = null
            _uiState.update {
                it.copy(
                    commandCenter = it.commandCenter.copy(
                        runningCommandKey = null,
                        runningCommandId = null,
                        isCancelling = false,
                        errorMessage = "Command cancelled before dispatch."
                    )
                )
            }
            return
        }

        _uiState.update {
            it.copy(commandCenter = it.commandCenter.copy(isCancelling = true))
        }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .cancelRemoteCommand(state.serverBaseUrl, androidId, deviceId, cmdId)
                .onSuccess { res ->
                    activeCommandJob?.cancel()
                    activeCommandJob = null
                    _uiState.update {
                        it.copy(
                            commandCenter = it.commandCenter.copy(
                                runningCommandKey = null,
                                runningCommandId = null,
                                isCancelling = false,
                                lastResult = res,
                                errorMessage = null
                            )
                        )
                    }
                }
                .onFailure { err ->
                    _uiState.update {
                        it.copy(
                            commandCenter = it.commandCenter.copy(
                                isCancelling = false,
                                errorMessage = err.message ?: "Unable to cancel command."
                            )
                        )
                    }
                }
        }
    }

    private var powerCountdownJob: Job? = null

    fun clearPowerMessages() {
        _uiState.update { it.copy(power = it.power.copy(errorMessage = null)) }
    }

    fun triggerPowerAction(action: String, delaySeconds: Int = 30, confirmed: Boolean = false) {
        val state = _uiState.value
        val androidId = state.androidDeviceId ?: return
        val device = state.pairedDevice ?: return
        if (state.power.isBusy) return
        val baseUrl = state.serverBaseUrl
        _uiState.update {
            it.copy(power = it.power.copy(isBusy = true, activeAction = action, errorMessage = null))
        }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .sendPowerAction(baseUrl, androidId, device.deviceId, action, delaySeconds, confirmed)
                .onSuccess { res ->
                    if (res.status == "Scheduled" && (res.delaySeconds ?: 0) > 0) {
                        startPowerCountdown(res.action, res.delaySeconds!!)
                    } else if (res.status == "Cancelled") {
                        powerCountdownJob?.cancel()
                        powerCountdownJob = null
                    }
                    _uiState.update {
                        it.copy(
                            power = it.power.copy(
                                isBusy = false,
                                activeAction = null,
                                scheduledAction = if (res.status == "Scheduled") res.action else if (res.status == "Cancelled") null else it.power.scheduledAction,
                                countdownSeconds = if (res.status == "Scheduled") res.delaySeconds else if (res.status == "Cancelled") null else it.power.countdownSeconds,
                                lastResult = res,
                                errorMessage = null
                            )
                        )
                    }
                }
                .onFailure { err ->
                    _uiState.update {
                        it.copy(
                            power = it.power.copy(
                                isBusy = false,
                                activeAction = null,
                                errorMessage = err.message ?: "Power action failed."
                            )
                        )
                    }
                }
        }
    }

    private fun startPowerCountdown(action: String, seconds: Int) {
        powerCountdownJob?.cancel()
        powerCountdownJob = viewModelScope.launch {
            var remaining = seconds
            while (remaining > 0) {
                kotlinx.coroutines.delay(1_000L)
                remaining--
                _uiState.update {
                    it.copy(power = it.power.copy(scheduledAction = action, countdownSeconds = remaining))
                }
            }
            _uiState.update {
                it.copy(power = it.power.copy(scheduledAction = null, countdownSeconds = null))
            }
        }
    }

    fun refreshDeviceStatus() {
        val androidId = _uiState.value.androidDeviceId ?: return
        val device = _uiState.value.pairedDevice ?: return
        val baseUrl = _uiState.value.serverBaseUrl
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .getDeviceStatus(baseUrl, androidId, device.deviceId)
                .onSuccess { status ->
                    _uiState.update { it.copy(pairedDevice = status) }
                }
        }
    }

    fun updateServerUrl(url: String) {
        _uiState.update { it.copy(serverBaseUrl = url) }
    }

    fun clearError() {
        _uiState.update { it.copy(errorMessage = null) }
    }

    fun confirmPairing() {
        val bootstrap = _uiState.value.pendingBootstrap ?: return
        _uiState.update { it.copy(isLoading = true, errorMessage = null) }

        viewModelScope.launch {
            val apiClient = DroidDeskApiClient(AndroidKeystoreIdentityManager())
            val androidId = _uiState.value.androidDeviceId ?: run {
                val regResult = apiClient.registerDevice(bootstrap.serverBaseUrl, android.os.Build.MODEL ?: "AndroidClient")
                val newId = regResult.getOrElse { err ->
                    _uiState.update {
                        it.copy(
                            isLoading = false,
                            errorMessage = "Registration failed: ${err.message ?: "Cannot reach backend"}"
                        )
                    }
                    return@launch
                }
                prefs?.edit()?.putString("android_device_id", newId)?.apply()
                _uiState.update { it.copy(androidDeviceId = newId) }
                newId
            }

            val pairResult = apiClient.initiatePairing(
                baseUrl = bootstrap.serverBaseUrl,
                androidDeviceId = androidId,
                targetDeviceId = bootstrap.targetDeviceId,
                challengeToken = bootstrap.challengeToken
            )

            pairResult.onSuccess {
                prefs?.edit()
                    ?.putString("paired_target_device_id", bootstrap.targetDeviceId)
                    ?.putString("paired_target_device_name", bootstrap.targetDeviceName)
                    ?.putString("server_base_url", bootstrap.serverBaseUrl)
                    ?.apply()
                _uiState.update {
                    it.copy(
                        isLoading = false,
                        pairedDevice = DeviceStatusUiModel(
                            deviceId = bootstrap.targetDeviceId,
                            deviceName = bootstrap.targetDeviceName,
                            isOnline = true,
                            cpuUsagePercent = 0.0,
                            ramUsagePercent = 0.0,
                            diskUsagePercent = 0.0,
                            windowsVersion = "Windows 11",
                            agentVersion = "0.1.0",
                            lastHeartbeatUtc = "Awaiting approval"
                        ),
                        isConnected = true,
                        currentScreen = DroidDeskScreen.DeviceDashboard,
                        errorMessage = null
                    )
                }
                refreshDeviceStatus()
            }.onFailure { err ->
                _uiState.update {
                    it.copy(
                        isLoading = false,
                        errorMessage = "Pairing failed: ${err.message ?: "Invalid or expired challenge"}"
                    )
                }
            }
        }
    }

    fun navigateBack() {
        val prev = when (_uiState.value.currentScreen) {
            DroidDeskScreen.Splash -> DroidDeskScreen.Splash
            DroidDeskScreen.Onboarding -> DroidDeskScreen.Onboarding
            DroidDeskScreen.WelcomePairing -> DroidDeskScreen.WelcomePairing
            DroidDeskScreen.PairingMethod -> DroidDeskScreen.WelcomePairing
            DroidDeskScreen.QrScanner -> DroidDeskScreen.PairingMethod
            DroidDeskScreen.ManualPairing -> DroidDeskScreen.PairingMethod
            DroidDeskScreen.PairingConfirmation -> DroidDeskScreen.PairingMethod
            DroidDeskScreen.DeviceDashboard -> DroidDeskScreen.WelcomePairing
            DroidDeskScreen.DeviceDetails -> DroidDeskScreen.DeviceDashboard
            DroidDeskScreen.ConnectionStatus -> DroidDeskScreen.DeviceDashboard
            DroidDeskScreen.Settings -> DroidDeskScreen.WelcomePairing
            DroidDeskScreen.RemoteDesktopViewer -> DroidDeskScreen.DeviceDashboard
            DroidDeskScreen.FileManager -> DroidDeskScreen.DeviceDashboard
            DroidDeskScreen.CommandCenter -> DroidDeskScreen.DeviceDashboard
            DroidDeskScreen.PowerControls -> DroidDeskScreen.DeviceDashboard
        }
        _uiState.update { it.copy(currentScreen = prev, errorMessage = null) }
    }

    private val inputStateLock = Any()
    private val inputSequence = java.util.concurrent.atomic.AtomicLong(0)
    private var activeMouseDownPoint: Pair<Float, Float>? = null
    private val pressedKeys = mutableSetOf<Int>()

    fun attachWebRtcClient(client: AndroidWebRtcClient) {
        webRtcClient = client
    }

    fun sendLocalIceCandidate(candidate: IceCandidate) {
        val sessionId = _uiState.value.activeSessionId ?: return
        val androidId = _uiState.value.androidDeviceId ?: return
        val payload = JSONObject().apply {
            put("candidate", candidate.sdp)
            put("sdpMid", candidate.sdpMid ?: "")
            put("sdpMLineIndex", candidate.sdpMLineIndex)
        }.toString()
        viewModelScope.launch {
            runCatching {
                signalRClient.sendSignalingMessage(sessionId, androidId, "ice", payload)
            }
        }
    }

    fun sendMouseTap(normalizedX: Float, normalizedY: Float, isRightClick: Boolean = false): Boolean =
        sendPointerEvent("mouse_click", normalizedX, normalizedY, button = if (isRightClick) "right" else "left")

    fun sendMouseDoubleTap(normalizedX: Float, normalizedY: Float): Boolean =
        sendPointerEvent("mouse_double_click", normalizedX, normalizedY)

    fun sendMouseMove(normalizedX: Float, normalizedY: Float): Boolean =
        sendPointerEvent("mouse_move", normalizedX, normalizedY)

    fun sendMouseDown(normalizedX: Float, normalizedY: Float): Boolean {
        val sent = sendPointerEvent("mouse_down", normalizedX, normalizedY, button = "left")
        if (sent) {
            synchronized(inputStateLock) { activeMouseDownPoint = normalizedX to normalizedY }
        }
        return sent
    }

    fun sendMouseUp(normalizedX: Float, normalizedY: Float): Boolean {
        val sent = sendPointerEvent("mouse_up", normalizedX, normalizedY, button = "left")
        synchronized(inputStateLock) { activeMouseDownPoint = null }
        return sent
    }

    fun sendScroll(normalizedX: Float, normalizedY: Float, deltaY: Int): Boolean {
        if (deltaY == 0 || deltaY !in -1200..1200) return false
        return sendPointerEvent("scroll", normalizedX, normalizedY, deltaY = deltaY)
    }

    private fun sendPointerEvent(
        type: String,
        normalizedX: Float,
        normalizedY: Float,
        button: String? = null,
        deltaY: Int? = null
    ): Boolean {
        val sessionId = _uiState.value.activeSessionId?.takeIf { it.isNotBlank() } ?: return false
        if (!normalizedX.isFinite() || !normalizedY.isFinite()) return false
        if (normalizedX !in 0f..1f || normalizedY !in 0f..1f) return false
        val seq = inputSequence.incrementAndGet()
        val payload = JSONObject().apply {
            put("sessionId", sessionId)
            put("type", type)
            put("x", normalizedX.toDouble())
            put("y", normalizedY.toDouble())
            put("seq", seq)
            if (button != null) put("button", button)
            if (deltaY != null) put("deltaY", deltaY)
        }.toString()
        return webRtcClient?.sendInputJson(payload) ?: false
    }

    fun sendKeyInput(keyCode: Int, isDown: Boolean = true): Boolean {
        val sessionId = _uiState.value.activeSessionId?.takeIf { it.isNotBlank() } ?: return false
        if (keyCode !in 1..254) return false
        val seq = inputSequence.incrementAndGet()
        val payload = JSONObject().apply {
            put("sessionId", sessionId)
            put("type", "key")
            put("keyCode", keyCode)
            put("isDown", isDown)
            put("seq", seq)
        }.toString()
        val sent = webRtcClient?.sendInputJson(payload) ?: false
        if (sent) {
            synchronized(inputStateLock) {
                if (isDown) pressedKeys.add(keyCode) else pressedKeys.remove(keyCode)
            }
        }
        return sent
    }

    fun onDataChannelStateChanged(state: org.webrtc.DataChannel.State) {
        if (state == org.webrtc.DataChannel.State.CLOSING || state == org.webrtc.DataChannel.State.CLOSED) {
            releaseAllActiveInputs(sendOverChannel = false)
        }
    }

    fun releaseAllActiveInputs(sendOverChannel: Boolean = true) {
        val mousePoint: Pair<Float, Float>?
        val keys: List<Int>
        synchronized(inputStateLock) {
            mousePoint = activeMouseDownPoint
            keys = pressedKeys.toList()
            activeMouseDownPoint = null
            pressedKeys.clear()
        }

        if (sendOverChannel && webRtcClient?.isDataChannelOpen() == true) {
            if (mousePoint != null) {
                sendPointerEvent("mouse_up", mousePoint.first, mousePoint.second, button = "left")
            }
            for (vk in keys) {
                val sessionId = _uiState.value.activeSessionId?.takeIf { it.isNotBlank() } ?: continue
                val payload = JSONObject().apply {
                    put("sessionId", sessionId)
                    put("type", "key")
                    put("keyCode", vk)
                    put("isDown", false)
                    put("seq", inputSequence.incrementAndGet())
                }.toString()
                webRtcClient?.sendInputJson(payload)
            }
        }
    }

    fun onWebRtcConnectionStateChanged(newState: PeerConnection.PeerConnectionState) {
        when (newState) {
            PeerConnection.PeerConnectionState.CONNECTED ->
                _uiState.update { it.copy(connectionState = RemoteConnectionState.Connected, isConnected = true) }
            PeerConnection.PeerConnectionState.CONNECTING ->
                _uiState.update { it.copy(connectionState = RemoteConnectionState.Negotiating, isConnected = false) }
            PeerConnection.PeerConnectionState.FAILED -> {
                releaseAllActiveInputs(sendOverChannel = false)
                _uiState.update { it.copy(connectionState = RemoteConnectionState.Failed, isConnected = false, errorMessage = "WebRTC peer connection failed.") }
            }
            PeerConnection.PeerConnectionState.DISCONNECTED,
            PeerConnection.PeerConnectionState.CLOSED -> {
                releaseAllActiveInputs(sendOverChannel = false)
                _uiState.update { it.copy(connectionState = RemoteConnectionState.Disconnected, isConnected = false) }
            }
            else -> Unit
        }
    }

    fun startRemoteSession(sessionId: String = "") {
        val androidId = _uiState.value.androidDeviceId
        val device = _uiState.value.pairedDevice
        if (androidId.isNullOrBlank() || device == null) {
            _uiState.update {
                it.copy(
                    connectionState = RemoteConnectionState.Failed,
                    isConnected = false,
                    errorMessage = "Pair a workstation before starting a remote session."
                )
            }
            return
        }
        val baseUrl = _uiState.value.serverBaseUrl
        _uiState.update {
            it.copy(
                connectionState = RemoteConnectionState.RequestingSession,
                isConnected = false,
                isReconnecting = false,
                errorMessage = null,
                currentScreen = DroidDeskScreen.RemoteDesktopViewer
            )
        }
        viewModelScope.launch {
            DroidDeskApiClient(AndroidKeystoreIdentityManager())
                .createRemoteSession(baseUrl, androidId, device.deviceId)
                .onSuccess { realSessionId ->
                    _uiState.update {
                        it.copy(
                            activeSessionId = realSessionId,
                            connectionState = RemoteConnectionState.ConnectingToAgent,
                            isConnected = false
                        )
                    }
                    signalRClient.connectAndJoin(
                        baseUrl = baseUrl,
                        sessionId = realSessionId,
                        deviceId = androidId,
                        onMessage = { msg ->
                            if (msg.senderDeviceId == androidId) return@connectAndJoin
                            when (msg.messageType.lowercase()) {
                                "answer" -> {
                                    webRtcClient?.setRemoteAnswer(msg.payload)
                                    isRemoteDescriptionSet = true
                                    pendingIceCandidates.forEach { webRtcClient?.addIceCandidate(it) }
                                    pendingIceCandidates.clear()
                                    _uiState.update { it.copy(connectionState = RemoteConnectionState.Negotiating) }
                                }
                                "ice" -> {
                                    runCatching {
                                        val j = JSONObject(msg.payload)
                                        val cand = IceCandidate(
                                            j.optString("sdpMid"),
                                            j.optInt("sdpMLineIndex", 0),
                                            j.getString("candidate")
                                        )
                                        if (isRemoteDescriptionSet) {
                                            webRtcClient?.addIceCandidate(cand)
                                        } else {
                                            pendingIceCandidates.add(cand)
                                        }
                                    }
                                }
                            }
                        },
                        onClosed = { err ->
                            _uiState.update {
                                it.copy(
                                    connectionState = if (err != null) RemoteConnectionState.Failed else RemoteConnectionState.Disconnected,
                                    isConnected = false,
                                    errorMessage = err?.message
                                )
                            }
                        }
                    ).onSuccess {
                        _uiState.update { it.copy(connectionState = RemoteConnectionState.Negotiating) }
                        isRemoteDescriptionSet = false
                        pendingIceCandidates.clear()
                        webRtcClient?.startPeerConnection(
                            listOf(PeerConnection.IceServer.builder("stun:stun.l.google.com:19302").createIceServer())
                        )
                        webRtcClient?.createOffer { sdp ->
                            viewModelScope.launch {
                                signalRClient.sendSignalingMessage(realSessionId, androidId, "offer", sdp.description)
                            }
                        }
                    }.onFailure { err ->
                        _uiState.update {
                            it.copy(
                                connectionState = RemoteConnectionState.Failed,
                                isConnected = false,
                                errorMessage = "SignalR connection failed: ${err.message ?: "Unknown error"}"
                            )
                        }
                    }
                }
                .onFailure { err ->
                    _uiState.update {
                        it.copy(
                            connectionState = RemoteConnectionState.Failed,
                            isConnected = false,
                            errorMessage = "Session request failed: ${err.message ?: "Backend unreachable"}"
                        )
                    }
                }
        }
    }

    fun disconnectRemoteSession() {
        releaseAllActiveInputs(sendOverChannel = true)
        inputSequence.set(0)
        signalRClient.disconnect()
        webRtcClient?.dispose()
        webRtcClient = null
        pendingIceCandidates.clear()
        isRemoteDescriptionSet = false
        _uiState.update {
            it.copy(
                activeSessionId = null,
                connectionState = RemoteConnectionState.Disconnected,
                isConnected = false,
                isReconnecting = false,
                currentScreen = DroidDeskScreen.DeviceDashboard
            )
        }
    }
}
