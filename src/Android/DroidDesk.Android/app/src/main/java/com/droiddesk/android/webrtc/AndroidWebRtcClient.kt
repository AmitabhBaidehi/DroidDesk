package com.droiddesk.android.webrtc

import android.content.Context
import android.util.Log
import org.webrtc.DataChannel
import org.webrtc.DefaultVideoDecoderFactory
import org.webrtc.DefaultVideoEncoderFactory
import org.webrtc.EglBase
import org.webrtc.IceCandidate
import org.webrtc.MediaConstraints
import org.webrtc.MediaStream
import org.webrtc.MediaStreamTrack
import org.webrtc.PeerConnection
import org.webrtc.PeerConnectionFactory
import org.webrtc.RtpReceiver
import org.webrtc.RtpTransceiver
import org.webrtc.SdpObserver
import org.webrtc.SessionDescription
import org.webrtc.SurfaceViewRenderer
import org.webrtc.VideoSink
import org.webrtc.VideoTrack
import java.nio.ByteBuffer

/**
 * Native Android WebRTC client using stream-webrtc-android (org.webrtc).
 * Manages PeerConnection, hardware/software H.264 decoding, SurfaceViewRenderer binding,
 * and DataChannel input transmission.
 */
class AndroidWebRtcClient(
    context: Context,
    private val onLocalIceCandidate: (IceCandidate) -> Unit,
    private val onConnectionStateChanged: (PeerConnection.PeerConnectionState) -> Unit,
    private val onDataChannelStateChanged: (DataChannel.State) -> Unit = {},
    private val onVideoFrameStats: (count: Long, width: Int, height: Int) -> Unit = { _, _, _ -> }
) {
    companion object {
        private const val TAG = "DroidDeskWebRTC"
        const val INPUT_CHANNEL_LABEL = "droiddesk-input"
        const val MAX_INPUT_MESSAGE_BYTES = 4096
    }
    val eglBase: EglBase = EglBase.create()
    private val factory: PeerConnectionFactory
    private var peerConnection: PeerConnection? = null
    private var inputChannel: DataChannel? = null
    private var remoteVideoTrack: VideoTrack? = null
    private var renderer: SurfaceViewRenderer? = null

    init {
        PeerConnectionFactory.initialize(
            PeerConnectionFactory.InitializationOptions.builder(context.applicationContext)
                .createInitializationOptions()
        )
        factory = PeerConnectionFactory.builder()
            .setVideoEncoderFactory(DefaultVideoEncoderFactory(eglBase.eglBaseContext, true, true))
            .setVideoDecoderFactory(DefaultVideoDecoderFactory(eglBase.eglBaseContext))
            .createPeerConnectionFactory()
    }

    private var isRendererInitialized = false
    private var attachedVideoTrack: VideoTrack? = null
    @Volatile var receivedFrameCount: Long = 0L
        private set
    @Volatile var lastFrameWidth: Int = 0
        private set
    @Volatile var lastFrameHeight: Int = 0
        private set
    @Volatile var lastFrameTimestampMs: Long = 0L
        private set

    private var lastReportedStatsMs = 0L

    private val frameCountingSink = VideoSink { frame ->
        val count = ++receivedFrameCount
        lastFrameWidth = frame.rotatedWidth
        lastFrameHeight = frame.rotatedHeight
        val now = System.currentTimeMillis()
        lastFrameTimestampMs = now
        if (count == 1L || now - lastReportedStatsMs >= 1000L) {
            lastReportedStatsMs = now
            Log.i(TAG, "Video frame #$count (${lastFrameWidth}x${lastFrameHeight})")
            onVideoFrameStats(count, lastFrameWidth, lastFrameHeight)
        }
        renderer?.onFrame(frame)
    }

    fun attachRenderer(surfaceViewRenderer: SurfaceViewRenderer) {
        if (renderer === surfaceViewRenderer && isRendererInitialized) return
        renderer = surfaceViewRenderer
        if (!isRendererInitialized) {
            surfaceViewRenderer.init(eglBase.eglBaseContext, null)
            isRendererInitialized = true
        }
        remoteVideoTrack?.let { attachTrack(it) }
    }

    private fun attachTrack(track: VideoTrack) {
        if (attachedVideoTrack === track) return
        attachedVideoTrack?.removeSink(frameCountingSink)
        attachedVideoTrack = track
        track.addSink(frameCountingSink)
    }

    fun startPeerConnection(iceServers: List<PeerConnection.IceServer>) {
        val config = PeerConnection.RTCConfiguration(iceServers)
        peerConnection = factory.createPeerConnection(config, object : PeerConnection.Observer {
            override fun onIceCandidate(candidate: IceCandidate) {
                Log.i(TAG, "Local ICE candidate: ${candidate.sdpMid}:${candidate.sdpMLineIndex} ${candidate.sdp}")
                onLocalIceCandidate(candidate)
            }

            override fun onConnectionChange(newState: PeerConnection.PeerConnectionState) {
                Log.i(TAG, "PeerConnection state: $newState")
                onConnectionStateChanged(newState)
            }

            override fun onAddTrack(receiver: RtpReceiver, mediaStreams: Array<out MediaStream>) {
                val track = receiver.track() as? VideoTrack ?: return
                Log.i(TAG, "onAddTrack video track received: ${track.id()}")
                remoteVideoTrack = track
                attachTrack(track)
            }

            override fun onTrack(transceiver: RtpTransceiver) {
                val track = transceiver.receiver.track() as? VideoTrack ?: return
                Log.i(TAG, "onTrack video track received: ${track.id()}")
                remoteVideoTrack = track
                attachTrack(track)
            }

            override fun onSignalingChange(state: PeerConnection.SignalingState) {
                Log.i(TAG, "Signaling state: $state")
            }
            override fun onIceConnectionChange(state: PeerConnection.IceConnectionState) {
                Log.i(TAG, "ICE connection state: $state")
            }
            override fun onIceConnectionReceivingChange(receiving: Boolean) {}
            override fun onIceGatheringChange(state: PeerConnection.IceGatheringState) {
                Log.i(TAG, "ICE gathering state: $state")
            }
            override fun onIceCandidatesRemoved(candidates: Array<out IceCandidate>) {}
            override fun onAddStream(stream: MediaStream) {}
            override fun onRemoveStream(stream: MediaStream) {}
            override fun onDataChannel(channel: DataChannel) {}
            override fun onRenegotiationNeeded() {}
        })

        // Explicitly negotiate a receive-only video transceiver so SDP offer contains m=video!
        peerConnection?.addTransceiver(
            MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO,
            RtpTransceiver.RtpTransceiverInit(RtpTransceiver.RtpTransceiverDirection.RECV_ONLY)
        )

        inputChannel = peerConnection?.createDataChannel(INPUT_CHANNEL_LABEL, DataChannel.Init())?.also { channel ->
            channel.registerObserver(object : DataChannel.Observer {
                override fun onBufferedAmountChange(previousAmount: Long) {}
                override fun onStateChange() {
                    Log.i(TAG, "DataChannel state: ${channel.state()}")
                    onDataChannelStateChanged(channel.state())
                }
                override fun onMessage(buffer: DataChannel.Buffer) {}
            })
        }
    }

    fun createOffer(onOfferCreated: (SessionDescription) -> Unit) {
        val pc = peerConnection ?: return
        val constraints = MediaConstraints().apply {
            mandatory.add(MediaConstraints.KeyValuePair("OfferToReceiveVideo", "true"))
            mandatory.add(MediaConstraints.KeyValuePair("OfferToReceiveAudio", "false"))
        }
        pc.createOffer(object : SdpObserver {
            override fun onCreateSuccess(sdp: SessionDescription) {
                Log.i(TAG, "SDP offer created len=${sdp.description.length} hasVideo=${sdp.description.contains("m=video")} hasVP8=${sdp.description.contains("VP8", ignoreCase = true)}")
                pc.setLocalDescription(object : SdpObserver {
                    override fun onSetSuccess() { onOfferCreated(sdp) }
                    override fun onSetFailure(error: String?) { Log.e(TAG, "setLocalDescription failed: $error") }
                    override fun onCreateSuccess(p0: SessionDescription?) {}
                    override fun onCreateFailure(p0: String?) {}
                }, sdp)
            }
            override fun onCreateFailure(error: String?) { Log.e(TAG, "createOffer failed: $error") }
            override fun onSetSuccess() {}
            override fun onSetFailure(error: String?) {}
        }, constraints)
    }

    fun setRemoteAnswer(sdpAnswer: String) {
        Log.i(TAG, "Setting remote SDP answer len=${sdpAnswer.length} hasVideo=${sdpAnswer.contains("m=video")} hasVP8=${sdpAnswer.contains("VP8", ignoreCase = true)}")
        peerConnection?.setRemoteDescription(object : SdpObserver {
            override fun onSetSuccess() { Log.i(TAG, "Remote SDP answer applied successfully") }
            override fun onSetFailure(error: String?) { Log.e(TAG, "setRemoteDescription failed: $error") }
            override fun onCreateSuccess(p0: SessionDescription?) {}
            override fun onCreateFailure(p0: String?) {}
        }, SessionDescription(SessionDescription.Type.ANSWER, sdpAnswer))
    }

    fun addIceCandidate(candidate: IceCandidate) {
        peerConnection?.addIceCandidate(candidate)
    }

    fun isDataChannelOpen(): Boolean = inputChannel?.state() == DataChannel.State.OPEN

    fun sendInputJson(json: String): Boolean {
        if (json.isBlank()) return false
        val bytes = json.toByteArray(Charsets.UTF_8)
        if (bytes.size > MAX_INPUT_MESSAGE_BYTES) return false
        val channel = inputChannel ?: return false
        if (channel.state() != DataChannel.State.OPEN) return false
        return try {
            val buffer = ByteBuffer.wrap(bytes)
            channel.send(DataChannel.Buffer(buffer, false))
        } catch (_: Exception) {
            false
        }
    }

    fun dispose() {
        renderer?.let { remoteVideoTrack?.removeSink(it) }
        renderer?.release()
        renderer = null
        try {
            inputChannel?.unregisterObserver()
            inputChannel?.close()
        } catch (_: Exception) {
        } finally {
            inputChannel = null
        }
        peerConnection?.close()
        peerConnection?.dispose()
        factory.dispose()
        eglBase.release()
    }
}
