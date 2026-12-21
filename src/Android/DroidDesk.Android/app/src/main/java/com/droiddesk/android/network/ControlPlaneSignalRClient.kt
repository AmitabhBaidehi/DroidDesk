package com.droiddesk.android.network

import android.util.Base64
import com.droiddesk.android.security.AndroidKeystoreIdentityManager
import com.microsoft.signalr.HubConnection
import com.microsoft.signalr.HubConnectionBuilder
import com.microsoft.signalr.HubConnectionState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okio.Buffer
import java.security.MessageDigest
import java.security.SecureRandom
import java.time.Instant

data class SignalingMessage(
    val sessionId: String,
    val senderDeviceId: String,
    val messageType: String,
    val payload: String
)

class ControlPlaneSignalRClient {
    private var hubConnection: HubConnection? = null
    private var isSubscribed = false
    private val random = SecureRandom()
    private val keyStore by lazy { AndroidKeystoreIdentityManager() }
    private val keyAlias = "droiddesk_device_identity"

    suspend fun connectAndJoin(
        baseUrl: String,
        sessionId: String,
        deviceId: String,
        onMessage: (SignalingMessage) -> Unit,
        onClosed: (Throwable?) -> Unit
    ): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            disconnect()
            val hubUrl = "${baseUrl.trimEnd('/')}/api/v1/hubs/control-plane"
            val conn = HubConnectionBuilder.create(hubUrl)
                .setHttpClientBuilderCallback { builder ->
                    builder.addInterceptor { chain ->
                        val original = chain.request()
                        val bodyBytes = original.body?.let { body ->
                            val buf = Buffer()
                            body.writeTo(buf)
                            buf.readByteArray()
                        } ?: ByteArray(0)
                        val encodedPath = original.url.encodedPath
                        val encodedQuery = original.url.encodedQuery
                        val pathAndQuery = if (encodedQuery.isNullOrEmpty()) encodedPath else "$encodedPath?$encodedQuery"
                        val timestamp = Instant.now().toString()
                        val nonceBytes = ByteArray(16).also { random.nextBytes(it) }
                        val nonce = nonceBytes.joinToString("") { "%02x".format(it) }
                        val bodyHash = MessageDigest.getInstance("SHA-256").digest(bodyBytes)
                            .joinToString("") { "%02x".format(it) }
                        val canonical = "${original.method.uppercase()}\n$pathAndQuery\n$timestamp\n$nonce\n$bodyHash"
                        val sig = Base64.encodeToString(
                            keyStore.signData(keyAlias, canonical.toByteArray(Charsets.UTF_8)),
                            Base64.NO_WRAP
                        )
                        val signedReq = original.newBuilder()
                            .header("X-DroidDesk-DeviceId", deviceId)
                            .header("X-DroidDesk-Timestamp", timestamp)
                            .header("X-DroidDesk-Nonce", nonce)
                            .header("X-DroidDesk-Signature", sig)
                            .build()
                        chain.proceed(signedReq)
                    }
                }
                .build()
            if (!isSubscribed) {
                conn.on(
                    "ReceiveSignalingMessage",
                    { msg: Map<String, Any?> ->
                        val sId = msg["sessionId"]?.toString() ?: ""
                        val sender = msg["senderDeviceId"]?.toString() ?: ""
                        val type = msg["messageType"]?.toString() ?: ""
                        val payload = msg["payload"]?.toString() ?: ""
                        onMessage(SignalingMessage(sId, sender, type, payload))
                    },
                    Map::class.java
                )
                isSubscribed = true
            }
            conn.onClosed { err -> onClosed(err) }
            conn.start().blockingAwait()
            conn.invoke("JoinSessionAsync", sessionId, deviceId).blockingAwait()
            hubConnection = conn
        }
    }

    suspend fun sendSignalingMessage(
        sessionId: String,
        senderDeviceId: String,
        messageType: String,
        payload: String
    ): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val conn = hubConnection ?: error("SignalR is not connected.")
            if (conn.connectionState != HubConnectionState.CONNECTED) {
                error("SignalR connection state is ${conn.connectionState}.")
            }
            val dto = mapOf(
                "sessionId" to sessionId,
                "senderDeviceId" to senderDeviceId,
                "messageType" to messageType,
                "payload" to payload
            )
            conn.invoke("SendSignalingMessageAsync", dto).blockingAwait()
        }
    }

    fun disconnect() {
        runCatching {
            hubConnection?.stop()?.blockingAwait()
        }
        hubConnection = null
        isSubscribed = false
    }
}
