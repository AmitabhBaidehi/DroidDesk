package com.droiddesk.android.network

import com.microsoft.signalr.HubConnection
import com.microsoft.signalr.HubConnectionBuilder
import com.microsoft.signalr.HubConnectionState

class ControlPlaneSignalingClient(
    private val baseUrl: String,
    private val onSdpOffer: (String) -> Unit,
    private val onSdpAnswer: (String) -> Unit,
    private val onIceCandidate: (String, String?, Int) -> Unit,
    private val onSessionClosed: () -> Unit = {}
) {
    private var connection: HubConnection? = null

    fun connect(sessionId: String) {
        val hubUrl = "${baseUrl.trimEnd('/')}/hubs/control-plane"
        val hub = HubConnectionBuilder.create(hubUrl).build()

        hub.on("ReceiveSdpOffer", { sdp: String -> onSdpOffer(sdp) }, String::class.java)
        hub.on("ReceiveSdpAnswer", { sdp: String -> onSdpAnswer(sdp) }, String::class.java)
        hub.on(
            "ReceiveIceCandidate",
            { candidate: String, sdpMid: String?, sdpMLineIndex: Int ->
                onIceCandidate(candidate, sdpMid, sdpMLineIndex)
            },
            String::class.java,
            String::class.java,
            Int::class.java
        )
        hub.on("SessionClosed", { onSessionClosed() })

        hub.start().blockingAwait()
        if (hub.connectionState == HubConnectionState.CONNECTED) {
            hub.send("JoinSessionAsync", sessionId)
        }
        connection = hub
    }

    fun sendSdpOffer(sessionId: String, sdp: String) {
        connection?.send("SendSdpOfferAsync", sessionId, sdp)
    }

    fun sendSdpAnswer(sessionId: String, sdp: String) {
        connection?.send("SendSdpAnswerAsync", sessionId, sdp)
    }

    fun sendIceCandidate(sessionId: String, candidate: String, sdpMid: String?, sdpMLineIndex: Int) {
        connection?.send("SendIceCandidateAsync", sessionId, candidate, sdpMid ?: "", sdpMLineIndex)
    }

    fun disconnect() {
        runCatching { connection?.stop()?.blockingAwait() }
        connection = null
    }
}
