package com.droiddesk.android.network

import android.util.Base64
import com.droiddesk.android.security.DeviceIdentityKeyStore
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.BufferedReader
import java.io.InputStream
import java.io.OutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.security.SecureRandom
import java.time.Instant
import java.util.UUID
import kotlin.math.pow

data class CommandProfileUiModel(
    val key: String,
    val title: String,
    val description: String,
    val requiresConfirmation: Boolean,
    val timeoutSeconds: Int
)

data class CommandResultUiModel(
    val commandId: String,
    val commandKey: String,
    val state: String,
    val exitCode: Int?,
    val standardOutput: String?,
    val standardError: String?,
    val requestedAtUtc: String,
    val completedAtUtc: String
)

data class PowerResultUiModel(
    val operationId: String,
    val action: String,
    val status: String,
    val delaySeconds: Int?,
    val scheduledForUtc: String?,
    val message: String,
    val updatedAtUtc: String,
    val correlationId: String
)

data class DeviceStatusUiModel(
    val deviceId: String,
    val deviceName: String,
    val isOnline: Boolean,
    val cpuUsagePercent: Double,
    val ramUsagePercent: Double,
    val diskUsagePercent: Double,
    val windowsVersion: String,
    val agentVersion: String,
    val lastHeartbeatUtc: String
)

data class CoreCpuTelemetryUiModel(
    val coreIndex: Int,
    val usagePercent: Double?
)

data class DiskTelemetryUiModel(
    val driveLetter: String,
    val volumeLabel: String,
    val fileSystem: String,
    val totalBytes: Long,
    val usedBytes: Long,
    val freeBytes: Long,
    val usagePercent: Double,
    val readBytesPerSec: Double? = null,
    val writeBytesPerSec: Double? = null,
    val readOpsPerSec: Double? = null,
    val writeOpsPerSec: Double? = null
)

data class NetworkAdapterUiModel(
    val name: String,
    val status: String,
    val ipv4Addresses: List<String>,
    val ipv6Addresses: List<String>,
    val receivedBytes: Long,
    val sentBytes: Long,
    val linkSpeedMbps: Long?
)

data class ProcessTelemetryUiModel(
    val processId: Int,
    val processName: String,
    val cpuPercent: Double?,
    val workingSetBytes: Long
)

data class TelemetrySnapshotUiModel(
    val sourceDeviceId: String,
    val capturedAtUtc: String,
    val cpuPercent: Double?,
    val processorName: String,
    val logicalCores: Int,
    val cpuMhz: Int?,
    val perCore: List<CoreCpuTelemetryUiModel>?,
    val memoryTotalBytes: Long,
    val memoryUsedBytes: Long,
    val memoryAvailableBytes: Long,
    val memoryPercent: Double,
    val memoryPressure: String,
    val pagefileTotalBytes: Long?,
    val pagefileUsedBytes: Long?,
    val disks: List<DiskTelemetryUiModel>,
    val networkConnected: Boolean,
    val downloadBytesPerSec: Double?,
    val uploadBytesPerSec: Double?,
    val totalReceivedBytes: Long,
    val totalSentBytes: Long,
    val adapters: List<NetworkAdapterUiModel>,
    val processes: List<ProcessTelemetryUiModel>,
    val computerName: String,
    val windowsVersion: String,
    val windowsBuild: String,
    val uptimeSeconds: Long,
    val lastBootTimeUtc: String?,
    val agentVersion: String,
    val agentHealth: String
)

data class TelemetryHistoryPointUiModel(
    val bucketUtc: String,
    val avgCpuPercent: Double,
    val maxCpuPercent: Double,
    val avgMemoryPercent: Double,
    val avgDiskPercent: Double,
    val avgDownloadBytesPerSec: Double,
    val avgUploadBytesPerSec: Double
)

class DroidDeskApiClient(
    private val keyStore: DeviceIdentityKeyStore,
    private val keyAlias: String = "droiddesk_device_identity"
) {
    private val random = SecureRandom()

    suspend fun resolvePairingCode(serverBaseUrl: String, code: String): Result<com.droiddesk.android.pairing.QrPairingBootstrap> = withContext(Dispatchers.IO) {
        runCatching {
            val cleanCode = code.filter { it.isDigit() }
            if (cleanCode.length != 6) error("Pairing code must be 6 digits.")
            val reqBody = JSONObject().apply { put("code", cleanCode) }.toString()
            val body = executeWithRetry(serverBaseUrl, "POST", "/api/v1/devices/pair/resolve", reqBody, null)
            val json = JSONObject(body)
            com.droiddesk.android.pairing.QrPairingBootstrap(
                targetDeviceId = json.getString("targetDeviceId"),
                targetDeviceName = json.getString("targetDeviceName"),
                challengeToken = json.getString("challengeToken"),
                expiresAtUtc = json.getString("expiresAtUtc"),
                serverBaseUrl = serverBaseUrl.trimEnd('/')
            )
        }
    }

    suspend fun registerDevice(
        baseUrl: String,
        deviceName: String
    ): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val pubKeyBase64 = keyStore.getPublicKeyBase64(keyAlias)
            val payload = JSONObject().apply {
                put("deviceName", deviceName)
                put("role", 2) // AndroidClient
                put("publicKeyBase64", pubKeyBase64)
                put("platformInfo", "Android")
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/register", payload, null)
            JSONObject(body).getString("deviceId")
        }
    }

    suspend fun initiatePairing(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        challengeToken: String
    ): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val sig = Base64.encodeToString(
                keyStore.signData(keyAlias, challengeToken.toByteArray(Charsets.UTF_8)),
                Base64.NO_WRAP
            )
            val payload = JSONObject().apply {
                put("targetDeviceId", targetDeviceId)
                put("challengeToken", challengeToken)
                put("initiatorSignatureBase64", sig)
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/pair", payload, androidDeviceId)
            JSONObject(body).getString("pairingSessionId")
        }
    }

    suspend fun listFileRoots(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String
    ): Result<RemoteFileRoots> = withContext(Dispatchers.IO) {
        runCatching {
            val body = executeWithRetry(baseUrl, "GET", "/api/v1/devices/$targetDeviceId/files/roots", null, androidDeviceId)
            val json = JSONObject(body)
            val arr = json.optJSONArray("roots")
            val roots = if (arr != null) List(arr.length()) { idx -> arr.getString(idx) } else emptyList()
            RemoteFileRoots(
                roots = roots,
                maxUploadBytes = json.optLong("maxUploadBytes", 100L * 1024L * 1024L),
                chunkSizeBytes = json.optInt("chunkSizeBytes", 64 * 1024)
            )
        }
    }

    suspend fun listRemoteFiles(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        sessionId: String? = null
    ): Result<RemoteDirectoryListing> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("sessionId", sessionId ?: "00000000-0000-0000-0000-000000000000")
                put("rootAlias", rootAlias)
                put("relativePath", relativePath)
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/files/list", payload, androidDeviceId)
            val json = JSONObject(body)
            val entriesArr = json.optJSONArray("entries")
            val entries = if (entriesArr != null) {
                List(entriesArr.length()) { idx -> parseFileEntry(entriesArr.getJSONObject(idx)) }
            } else {
                emptyList()
            }
            RemoteDirectoryListing(
                rootAlias = json.optString("rootAlias", rootAlias),
                relativePath = json.optString("relativePath", relativePath),
                entries = entries
            )
        }
    }

    suspend fun createRemoteDirectory(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        sessionId: String? = null
    ): Result<RemoteFileEntry> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("target", JSONObject().apply {
                    put("sessionId", sessionId ?: "00000000-0000-0000-0000-000000000000")
                    put("rootAlias", rootAlias)
                    put("relativePath", relativePath)
                })
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/files/mkdir", payload, androidDeviceId)
            parseFileEntry(JSONObject(body))
        }
    }

    suspend fun renameRemoteEntry(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        newName: String,
        overwrite: Boolean = false,
        sessionId: String? = null
    ): Result<RemoteFileEntry> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("source", JSONObject().apply {
                    put("sessionId", sessionId ?: "00000000-0000-0000-0000-000000000000")
                    put("rootAlias", rootAlias)
                    put("relativePath", relativePath)
                })
                put("newName", newName)
                put("overwrite", overwrite)
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/files/rename", payload, androidDeviceId)
            parseFileEntry(JSONObject(body))
        }
    }

    suspend fun deleteRemoteEntry(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        recursive: Boolean = false,
        sessionId: String? = null
    ): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("target", JSONObject().apply {
                    put("sessionId", sessionId ?: "00000000-0000-0000-0000-000000000000")
                    put("rootAlias", rootAlias)
                    put("relativePath", relativePath)
                })
                put("recursive", recursive)
            }.toString()
            executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/files/delete", payload, androidDeviceId)
            Unit
        }
    }

    suspend fun uploadRemoteFile(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        overwrite: Boolean,
        contentLength: Long,
        sha256Hex: String,
        openStream: () -> InputStream,
        chunkSizeBytes: Int = 64 * 1024,
        sessionId: String? = null,
        onProgress: (bytesSent: Long, totalBytes: Long) -> Unit = { _, _ -> }
    ): Result<RemoteFileTransferResult> = withContext(Dispatchers.IO) {
        runCatching {
            val pathAndQuery = RemoteFilePathUtils.buildUploadPathAndQuery(
                targetDeviceId = targetDeviceId,
                rootAlias = rootAlias,
                relativePath = relativePath,
                overwrite = overwrite,
                sha256Hex = sha256Hex,
                sessionId = sessionId
            )
            val conn = (URL("${baseUrl.trimEnd('/')}$pathAndQuery").openConnection() as HttpURLConnection).apply {
                requestMethod = "POST"
                connectTimeout = 10_000
                readTimeout = 60_000
                doOutput = true
                setRequestProperty("X-Correlation-ID", UUID.randomUUID().toString().replace("-", ""))
                setRequestProperty("Accept", "application/json")
                setRequestProperty("Content-Type", "application/octet-stream")
                if (contentLength >= 0L) {
                    setFixedLengthStreamingMode(contentLength)
                } else {
                    setChunkedStreamingMode(chunkSizeBytes.coerceIn(4096, 256 * 1024))
                }
            }

            signHeaders(conn, "POST", pathAndQuery, androidDeviceId, sha256Hex)

            try {
                val buffer = ByteArray(chunkSizeBytes.coerceIn(4096, 256 * 1024))
                var totalSent = 0L
                openStream().use { input ->
                    conn.outputStream.use { output ->
                        while (true) {
                            currentCoroutineContext().ensureActive()
                            val read = input.read(buffer)
                            if (read <= 0) break
                            output.write(buffer, 0, read)
                            totalSent += read
                            onProgress(totalSent, contentLength)
                        }
                        output.flush()
                    }
                }

                val code = conn.responseCode
                val stream = if (code in 200..299) conn.inputStream else conn.errorStream
                val text = stream?.bufferedReader()?.use(BufferedReader::readText).orEmpty()
                if (code !in 200..299) {
                    error(extractFriendlyError(code, text))
                }
                val json = JSONObject(text)
                RemoteFileTransferResult(
                    rootAlias = json.optString("rootAlias", rootAlias),
                    relativePath = json.optString("relativePath", relativePath),
                    sizeBytes = json.optLong("sizeBytes", totalSent),
                    sha256Hex = json.optString("sha256Hex", sha256Hex),
                    lastModifiedUtc = json.optString("lastModifiedUtc", "")
                )
            } finally {
                conn.disconnect()
            }
        }
    }

    suspend fun downloadRemoteFile(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        rootAlias: String,
        relativePath: String,
        outputStream: OutputStream,
        chunkSizeBytes: Int = 64 * 1024,
        sessionId: String? = null,
        onProgress: (bytesReceived: Long, totalBytes: Long) -> Unit = { _, _ -> }
    ): Result<RemoteFileTransferResult> = withContext(Dispatchers.IO) {
        runCatching {
            val pathAndQuery = "/api/v1/devices/$targetDeviceId/files/download"
            val payload = JSONObject().apply {
                put("sessionId", sessionId ?: "00000000-0000-0000-0000-000000000000")
                put("rootAlias", rootAlias)
                put("relativePath", relativePath)
            }.toString()
            val bodyBytes = payload.toByteArray(Charsets.UTF_8)
            val bodyHash = MessageDigest.getInstance("SHA-256").digest(bodyBytes)
                .joinToString("") { "%02x".format(it) }

            val conn = (URL("${baseUrl.trimEnd('/')}$pathAndQuery").openConnection() as HttpURLConnection).apply {
                requestMethod = "POST"
                connectTimeout = 10_000
                readTimeout = 60_000
                doOutput = true
                setRequestProperty("X-Correlation-ID", UUID.randomUUID().toString().replace("-", ""))
                setRequestProperty("Content-Type", "application/json")
                setRequestProperty("Accept", "application/octet-stream")
            }

            signHeaders(conn, "POST", pathAndQuery, androidDeviceId, bodyHash)

            try {
                conn.outputStream.use { it.write(bodyBytes) }
                val code = conn.responseCode
                if (code !in 200..299) {
                    val errText = conn.errorStream?.bufferedReader()?.use(BufferedReader::readText).orEmpty()
                    error(extractFriendlyError(code, errText))
                }

                val expectedSize = conn.getHeaderField("X-DroidDesk-SizeBytes")?.toLongOrNull()
                    ?: conn.contentLengthLong
                val lastModified = conn.getHeaderField("X-DroidDesk-LastModifiedUtc").orEmpty()
                val digest = MessageDigest.getInstance("SHA-256")
                val buffer = ByteArray(chunkSizeBytes.coerceIn(4096, 256 * 1024))
                var received = 0L

                conn.inputStream.use { input ->
                    outputStream.use { out ->
                        while (true) {
                            currentCoroutineContext().ensureActive()
                            val read = input.read(buffer)
                            if (read <= 0) break
                            digest.update(buffer, 0, read)
                            out.write(buffer, 0, read)
                            received += read
                            onProgress(received, expectedSize)
                        }
                        out.flush()
                    }
                }

                val shaHex = digest.digest().joinToString("") { "%02x".format(it) }
                RemoteFileTransferResult(
                    rootAlias = rootAlias,
                    relativePath = relativePath,
                    sizeBytes = received,
                    sha256Hex = shaHex,
                    lastModifiedUtc = lastModified
                )
            } finally {
                conn.disconnect()
            }
        }
    }

    private fun parseFileEntry(json: JSONObject): RemoteFileEntry = RemoteFileEntry(
        name = json.getString("name"),
        relativePath = json.optString("relativePath", json.getString("name")),
        isDirectory = json.optBoolean("isDirectory", false),
        sizeBytes = json.optLong("sizeBytes", 0L),
        lastModifiedUtc = json.optString("lastModifiedUtc", "")
    )

    private fun signHeaders(
        conn: HttpURLConnection,
        method: String,
        pathAndQuery: String,
        deviceId: String,
        bodySha256Hex: String
    ) {
        val timestamp = Instant.now().toString()
        val nonceBytes = ByteArray(16).also { random.nextBytes(it) }
        val nonce = nonceBytes.joinToString("") { "%02x".format(it) }
        val canonical = "${method.uppercase()}\n$pathAndQuery\n$timestamp\n$nonce\n$bodySha256Hex"
        val sig = Base64.encodeToString(
            keyStore.signData(keyAlias, canonical.toByteArray(Charsets.UTF_8)),
            Base64.NO_WRAP
        )
        conn.setRequestProperty("X-DroidDesk-DeviceId", deviceId)
        conn.setRequestProperty("X-DroidDesk-Timestamp", timestamp)
        conn.setRequestProperty("X-DroidDesk-Nonce", nonce)
        conn.setRequestProperty("X-DroidDesk-Signature", sig)
    }

    private fun extractFriendlyError(code: Int, rawBody: String): String {
        val parsedMsg = runCatching { JSONObject(rawBody).optString("message") }.getOrNull()
            ?.takeIf { it.isNotBlank() }
        return when (code) {
            401, 403 -> parsedMsg ?: "Access denied. Check device pairing and permissions."
            404 -> parsedMsg ?: "File or folder was not found."
            409 -> parsedMsg ?: "An item with that name already exists."
            413 -> parsedMsg ?: "File exceeds the maximum allowed upload size."
            else -> parsedMsg ?: "Request failed (HTTP $code)."
        }
    }

    suspend fun listCommandProfiles(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String
    ): Result<List<CommandProfileUiModel>> = withContext(Dispatchers.IO) {
        runCatching {
            val body = executeWithRetry(baseUrl, "GET", "/api/v1/devices/$targetDeviceId/commands/profiles", null, androidDeviceId)
            val arr = org.json.JSONArray(body)
            List(arr.length()) { idx ->
                val obj = arr.getJSONObject(idx)
                CommandProfileUiModel(
                    key = obj.getString("key"),
                    title = obj.optString("title", obj.getString("key")),
                    description = obj.optString("description", ""),
                    requiresConfirmation = obj.optBoolean("requiresConfirmation", false),
                    timeoutSeconds = obj.optInt("timeoutSeconds", 15)
                )
            }
        }
    }

    suspend fun executeAllowlistedCommand(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        commandKey: String,
        sessionId: String? = null
    ): Result<CommandResultUiModel> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("commandKey", commandKey)
                if (!sessionId.isNullOrBlank()) put("sessionId", sessionId)
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/commands/execute", payload, androidDeviceId)
            parseCommandResult(JSONObject(body))
        }
    }

    suspend fun getRemoteCommandStatus(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        commandId: String
    ): Result<CommandResultUiModel> = withContext(Dispatchers.IO) {
        runCatching {
            val body = executeWithRetry(baseUrl, "GET", "/api/v1/devices/$targetDeviceId/commands/$commandId", null, androidDeviceId)
            parseCommandResult(JSONObject(body))
        }
    }

    suspend fun cancelRemoteCommand(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        commandId: String
    ): Result<CommandResultUiModel> = withContext(Dispatchers.IO) {
        runCatching {
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/commands/$commandId/cancel", "{}", androidDeviceId)
            parseCommandResult(JSONObject(body))
        }
    }

    private fun parseCommandResult(json: JSONObject): CommandResultUiModel {
        val stateInt = json.optInt("state", 0)
        val stateLabel = when (stateInt) {
            1 -> "Queued"
            2 -> "Running"
            3 -> "Succeeded"
            4 -> "Failed"
            5 -> "Cancelled"
            6 -> "Rejected"
            else -> json.optString("state", "Completed")
        }
        return CommandResultUiModel(
            commandId = json.optString("commandId", ""),
            commandKey = json.optString("commandKey", ""),
            state = stateLabel,
            exitCode = if (json.has("exitCode") && !json.isNull("exitCode")) json.optInt("exitCode") else null,
            standardOutput = json.optString("standardOutput", "").takeIf { it.isNotBlank() && it != "null" },
            standardError = json.optString("standardError", "").takeIf { it.isNotBlank() && it != "null" },
            requestedAtUtc = json.optString("requestedAtUtc", ""),
            completedAtUtc = json.optString("completedAtUtc", "")
        )
    }

    suspend fun sendPowerAction(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        action: String,
        delaySeconds: Int = 30,
        confirmed: Boolean = false
    ): Result<PowerResultUiModel> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("action", action)
                put("delaySeconds", delaySeconds)
                put("confirmed", confirmed)
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/devices/$targetDeviceId/power", payload, androidDeviceId)
            val json = JSONObject(body)
            PowerResultUiModel(
                operationId = json.optString("operationId", ""),
                action = json.optString("action", action),
                status = json.optString("status", "Completed"),
                delaySeconds = if (json.has("delaySeconds") && !json.isNull("delaySeconds")) json.optInt("delaySeconds") else null,
                scheduledForUtc = json.optString("scheduledForUtc", "").takeIf { it.isNotBlank() && it != "null" },
                message = json.optString("message", ""),
                updatedAtUtc = json.optString("updatedAtUtc", ""),
                correlationId = json.optString("correlationId", "")
            )
        }
    }

    suspend fun createRemoteSession(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String
    ): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val payload = JSONObject().apply {
                put("targetWindowsDeviceId", targetDeviceId)
                put("requestedCapabilities", org.json.JSONArray().apply {
                    put("desktop.view")
                    put("desktop.input")
                })
            }.toString()
            val body = executeWithRetry(baseUrl, "POST", "/api/v1/sessions", payload, androidDeviceId)
            JSONObject(body).getString("sessionId")
        }
    }

    suspend fun getDeviceStatus(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String
    ): Result<DeviceStatusUiModel> = withContext(Dispatchers.IO) {
        runCatching {
            val path = "/api/v1/devices/$targetDeviceId/status"
            val body = executeWithRetry(baseUrl, "GET", path, null, androidDeviceId)
            val json = JSONObject(body)
            val summary = json.optJSONObject("latestSystemSummary")
            val totalMem = summary?.optLong("totalMemoryBytes", 1L)?.coerceAtLeast(1L) ?: 1L
            val availMem = summary?.optLong("availableMemoryBytes", 0L) ?: 0L
            val ramPct = ((totalMem - availMem).toDouble() / totalMem.toDouble()) * 100.0

            val disks = summary?.optJSONArray("disks")
            val diskPct = if (disks != null && disks.length() > 0) {
                val d0 = disks.getJSONObject(0)
                val total = d0.optLong("totalBytes", 1L).coerceAtLeast(1L)
                val free = d0.optLong("freeBytes", 0L)
                ((total - free).toDouble() / total.toDouble()) * 100.0
            } else 0.0

            DeviceStatusUiModel(
                deviceId = json.getString("deviceId"),
                deviceName = json.getString("deviceName"),
                isOnline = json.optBoolean("isOnline", false),
                cpuUsagePercent = summary?.optDouble("cpuUsagePercent", 0.0) ?: 0.0,
                ramUsagePercent = ramPct,
                diskUsagePercent = diskPct,
                windowsVersion = json.optString("windowsVersion", "Unknown"),
                agentVersion = json.optString("agentVersion", "Unknown"),
                lastHeartbeatUtc = json.optString("lastHeartbeatUtc", "Never")
            )
        }
    }

    suspend fun getLiveTelemetry(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        sort: String = "memory",
        maxProcesses: Int = 20
    ): Result<TelemetrySnapshotUiModel> = withContext(Dispatchers.IO) {
        runCatching {
            val safeSort = if (sort.equals("cpu", ignoreCase = true)) "cpu" else "memory"
            val path = "/api/v1/devices/$targetDeviceId/telemetry?sort=$safeSort&maxProcesses=$maxProcesses"
            val body = executeWithRetry(baseUrl, "GET", path, null, androidDeviceId)
            val json = JSONObject(body)
            val cpu = json.getJSONObject("cpu")
            val mem = json.getJSONObject("memory")
            val net = json.getJSONObject("network")
            val sys = json.getJSONObject("system")

            val disksArr = json.optJSONArray("disks") ?: org.json.JSONArray()
            val disks = List(disksArr.length()) { i ->
                val d = disksArr.getJSONObject(i)
                DiskTelemetryUiModel(
                    driveLetter = d.optString("driveLetter", ""),
                    volumeLabel = d.optString("volumeLabel", "Local Disk"),
                    fileSystem = d.optString("fileSystem", ""),
                    totalBytes = d.optLong("totalBytes", 0L),
                    usedBytes = d.optLong("usedBytes", 0L),
                    freeBytes = d.optLong("freeBytes", 0L),
                    usagePercent = d.optDouble("usagePercent", 0.0),
                    readBytesPerSec = if (d.has("readBytesPerSec") && !d.isNull("readBytesPerSec")) d.optDouble("readBytesPerSec") else null,
                    writeBytesPerSec = if (d.has("writeBytesPerSec") && !d.isNull("writeBytesPerSec")) d.optDouble("writeBytesPerSec") else null,
                    readOpsPerSec = if (d.has("readOpsPerSec") && !d.isNull("readOpsPerSec")) d.optDouble("readOpsPerSec") else null,
                    writeOpsPerSec = if (d.has("writeOpsPerSec") && !d.isNull("writeOpsPerSec")) d.optDouble("writeOpsPerSec") else null
                )
            }

            val perCoreArr = cpu.optJSONArray("perCore")
            val perCore = perCoreArr?.let { arr ->
                List(arr.length()) { idx ->
                    val c = arr.getJSONObject(idx)
                    CoreCpuTelemetryUiModel(
                        coreIndex = c.optInt("coreIndex", idx),
                        usagePercent = if (c.has("usagePercent") && !c.isNull("usagePercent")) c.optDouble("usagePercent") else null
                    )
                }
            }

            val adaptersArr = net.optJSONArray("adapters") ?: org.json.JSONArray()
            val adapters = List(adaptersArr.length()) { i ->
                val a = adaptersArr.getJSONObject(i)
                val v4Arr = a.optJSONArray("iPv4Addresses") ?: a.optJSONArray("ipv4Addresses") ?: org.json.JSONArray()
                val v6Arr = a.optJSONArray("iPv6Addresses") ?: a.optJSONArray("ipv6Addresses") ?: org.json.JSONArray()
                NetworkAdapterUiModel(
                    name = a.optString("name", "Adapter"),
                    status = a.optString("status", "Unknown"),
                    ipv4Addresses = List(v4Arr.length()) { v4Arr.optString(it) },
                    ipv6Addresses = List(v6Arr.length()) { v6Arr.optString(it) },
                    receivedBytes = a.optLong("receivedBytes", 0L),
                    sentBytes = a.optLong("sentBytes", 0L),
                    linkSpeedMbps = if (a.has("linkSpeedMbps") && !a.isNull("linkSpeedMbps")) a.optLong("linkSpeedMbps") else null
                )
            }

            val procsArr = json.optJSONArray("processes") ?: org.json.JSONArray()
            val procs = List(procsArr.length()) { i ->
                val p = procsArr.getJSONObject(i)
                ProcessTelemetryUiModel(
                    processId = p.optInt("processId", 0),
                    processName = p.optString("processName", ""),
                    cpuPercent = if (p.has("cpuPercent") && !p.isNull("cpuPercent")) p.optDouble("cpuPercent") else null,
                    workingSetBytes = p.optLong("workingSetBytes", 0L)
                )
            }

            TelemetrySnapshotUiModel(
                sourceDeviceId = json.optString("sourceDeviceId", targetDeviceId),
                capturedAtUtc = json.optString("capturedAtUtc", ""),
                cpuPercent = if (cpu.has("overallPercent") && !cpu.isNull("overallPercent")) cpu.optDouble("overallPercent") else null,
                processorName = cpu.optString("processorName", "Windows Processor"),
                logicalCores = cpu.optInt("logicalCores", 0),
                cpuMhz = if (cpu.has("currentMhz") && !cpu.isNull("currentMhz")) cpu.optInt("currentMhz") else null,
                perCore = perCore,
                memoryTotalBytes = mem.optLong("totalBytes", 0L),
                memoryUsedBytes = mem.optLong("usedBytes", 0L),
                memoryAvailableBytes = mem.optLong("availableBytes", 0L),
                memoryPercent = mem.optDouble("usagePercent", 0.0),
                memoryPressure = mem.optString("pressureLevel", "Normal"),
                pagefileTotalBytes = if (mem.has("pagefileTotalBytes") && !mem.isNull("pagefileTotalBytes")) mem.optLong("pagefileTotalBytes") else null,
                pagefileUsedBytes = if (mem.has("pagefileUsedBytes") && !mem.isNull("pagefileUsedBytes")) mem.optLong("pagefileUsedBytes") else null,
                disks = disks,
                networkConnected = net.optBoolean("isConnected", false),
                downloadBytesPerSec = if (net.has("downloadBytesPerSec") && !net.isNull("downloadBytesPerSec")) net.optDouble("downloadBytesPerSec") else null,
                uploadBytesPerSec = if (net.has("uploadBytesPerSec") && !net.isNull("uploadBytesPerSec")) net.optDouble("uploadBytesPerSec") else null,
                totalReceivedBytes = net.optLong("totalReceivedBytes", 0L),
                totalSentBytes = net.optLong("totalSentBytes", 0L),
                adapters = adapters,
                processes = procs,
                computerName = sys.optString("computerName", ""),
                windowsVersion = sys.optString("windowsVersion", "Unknown"),
                windowsBuild = sys.optString("windowsBuild", ""),
                uptimeSeconds = sys.optLong("uptimeSeconds", 0L),
                lastBootTimeUtc = if (sys.has("lastBootTimeUtc") && !sys.isNull("lastBootTimeUtc")) sys.optString("lastBootTimeUtc") else null,
                agentVersion = sys.optString("agentVersion", "Unknown"),
                agentHealth = sys.optString("agentHealth", "Unknown")
            )
        }
    }

    suspend fun getTelemetryHistory(
        baseUrl: String,
        androidDeviceId: String,
        targetDeviceId: String,
        range: String = "15m"
    ): Result<List<TelemetryHistoryPointUiModel>> = withContext(Dispatchers.IO) {
        runCatching {
            val safeRange = when (range) {
                "1h", "24h" -> range
                else -> "15m"
            }
            val body = executeWithRetry(baseUrl, "GET", "/api/v1/devices/$targetDeviceId/telemetry/history?range=$safeRange", null, androidDeviceId)
            val json = JSONObject(body)
            val arr = json.optJSONArray("points") ?: org.json.JSONArray()
            List(arr.length()) { i ->
                val p = arr.getJSONObject(i)
                TelemetryHistoryPointUiModel(
                    bucketUtc = p.optString("bucketUtc", ""),
                    avgCpuPercent = p.optDouble("avgCpuPercent", 0.0),
                    maxCpuPercent = p.optDouble("maxCpuPercent", 0.0),
                    avgMemoryPercent = p.optDouble("avgMemoryPercent", 0.0),
                    avgDiskPercent = p.optDouble("avgDiskPercent", 0.0),
                    avgDownloadBytesPerSec = p.optDouble("avgDownloadBytesPerSec", 0.0),
                    avgUploadBytesPerSec = p.optDouble("avgUploadBytesPerSec", 0.0)
                )
            }
        }
    }

    private suspend fun executeWithRetry(
        baseUrl: String,
        method: String,
        pathAndQuery: String,
        bodyJson: String?,
        deviceId: String?
    ): String {
        val maxAttempts = 3
        val bodyBytes = bodyJson?.toByteArray(Charsets.UTF_8) ?: ByteArray(0)

        for (attempt in 1..maxAttempts) {
            val conn = (URL("${baseUrl.trimEnd('/')}$pathAndQuery").openConnection() as HttpURLConnection).apply {
                requestMethod = method
                connectTimeout = 10_000
                readTimeout = 15_000
                setRequestProperty("X-Correlation-ID", UUID.randomUUID().toString().replace("-", ""))
                setRequestProperty("Accept", "application/json")
            }

            if (deviceId != null) {
                val timestamp = Instant.now().toString()
                val nonceBytes = ByteArray(16).also { random.nextBytes(it) }
                val nonce = nonceBytes.joinToString("") { "%02x".format(it) }
                val bodyHash = MessageDigest.getInstance("SHA-256").digest(bodyBytes)
                    .joinToString("") { "%02x".format(it) }
                val canonical = "${method.uppercase()}\n$pathAndQuery\n$timestamp\n$nonce\n$bodyHash"
                val sig = Base64.encodeToString(
                    keyStore.signData(keyAlias, canonical.toByteArray(Charsets.UTF_8)),
                    Base64.NO_WRAP
                )
                conn.setRequestProperty("X-DroidDesk-DeviceId", deviceId)
                conn.setRequestProperty("X-DroidDesk-Timestamp", timestamp)
                conn.setRequestProperty("X-DroidDesk-Nonce", nonce)
                conn.setRequestProperty("X-DroidDesk-Signature", sig)
            }

            if (bodyJson != null) {
                conn.doOutput = true
                conn.setRequestProperty("Content-Type", "application/json")
                conn.outputStream.use { it.write(bodyBytes) }
            }

            try {
                val code = conn.responseCode
                val stream = if (code in 200..299) conn.inputStream else conn.errorStream
                val text = stream?.bufferedReader()?.use(BufferedReader::readText).orEmpty()
                if (code in 200..299) return text
                if (code < 500 || attempt == maxAttempts) {
                    error("HTTP $code: $text")
                }
            } finally {
                conn.disconnect()
            }

            val jitter = random.nextInt(200)
            val delayMs = (2.0.pow(attempt.toDouble()) * 250).toLong() + jitter
            delay(delayMs)
        }
        error("Request failed after $maxAttempts attempts")
    }
}
