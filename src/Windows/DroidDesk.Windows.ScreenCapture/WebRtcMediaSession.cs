using DroidDesk.Contracts.v1;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace DroidDesk.Windows.ScreenCapture;

/// <summary>
/// Manages a native SIPSorcery WebRTC PeerConnection with VP8 video track,
/// STUN/TURN ICE servers, DTLS-SRTP encryption, and DataChannel input transport.
/// </summary>
public sealed class WebRtcMediaSession : IDisposable
{
    public const string InputChannelLabel = "droiddesk-input";
    public const int MaxInputMessageBytes = 4096;

    private readonly RTCPeerConnection _peerConnection;
    private readonly MediaStreamTrack _videoTrack;
    private RTCDataChannel? _inputChannel;

    public event Action<RTCIceCandidateInit>? OnIceCandidateGenerated;
    public event Action<RTCPeerConnectionState>? OnConnectionStateChanged;
    public event Action<string>? OnDataChannelMessage;
    public event Action<bool>? OnDataChannelStateChanged;
    public bool IsDataChannelOpen { get; private set; }

    public RTCPeerConnectionState ConnectionState => _peerConnection.connectionState;

    public WebRtcMediaSession(IReadOnlyList<IceServerConfigDto> iceServers)
    {
        var rtcIceServers = iceServers.Select(s => new RTCIceServer
        {
            urls = s.Urls,
            username = s.Username,
            credential = s.Credential
        }).ToList();

        var config = new RTCConfiguration
        {
            iceServers = rtcIceServers
        };

        _peerConnection = new RTCPeerConnection(config);

        var vp8Format = new SDPAudioVideoMediaFormat(new VideoFormat(VideoCodecsEnum.VP8, 96, 90000));
        _videoTrack = new MediaStreamTrack(
            SDPMediaTypesEnum.video,
            false,
            [vp8Format],
            MediaStreamStatusEnum.SendOnly);
        _peerConnection.addTrack(_videoTrack);

        _peerConnection.onicecandidate += candidate =>
        {
            if (candidate is not null)
            {
                OnIceCandidateGenerated?.Invoke(new RTCIceCandidateInit
                {
                    candidate = candidate.candidate,
                    sdpMid = candidate.sdpMid,
                    sdpMLineIndex = candidate.sdpMLineIndex
                });
            }
        };

        _peerConnection.onconnectionstatechange += state =>
        {
            OnConnectionStateChanged?.Invoke(state);
        };

        _peerConnection.ondatachannel += channel =>
        {
            if (!string.Equals(channel.label, InputChannelLabel, StringComparison.Ordinal))
            {
                try { channel.close(); } catch { }
                return;
            }

            _inputChannel = channel;
            channel.onopen += () =>
            {
                IsDataChannelOpen = true;
                OnDataChannelStateChanged?.Invoke(true);
            };
            channel.onclose += () =>
            {
                IsDataChannelOpen = false;
                OnDataChannelStateChanged?.Invoke(false);
            };
            channel.onerror += _ =>
            {
                IsDataChannelOpen = false;
                OnDataChannelStateChanged?.Invoke(false);
            };
            channel.onmessage += (_, _, data) =>
            {
                if (data is null || data.Length == 0 || data.Length > MaxInputMessageBytes)
                {
                    return;
                }
                var text = System.Text.Encoding.UTF8.GetString(data);
                OnDataChannelMessage?.Invoke(text);
            };
        };
    }

    public async Task<RTCSessionDescriptionInit> CreateOfferAsync()
    {
        var offer = _peerConnection.createOffer(null);
        await _peerConnection.setLocalDescription(offer);
        return offer;
    }

    public async Task<RTCSessionDescriptionInit> AcceptOfferAndCreateAnswerAsync(string sdpOffer)
    {
        var setRemoteResult = _peerConnection.setRemoteDescription(new RTCSessionDescriptionInit
        {
            type = RTCSdpType.offer,
            sdp = sdpOffer
        });

        if (setRemoteResult != SetDescriptionResultEnum.OK)
        {
            throw new InvalidOperationException($"Failed to set remote SDP offer: {setRemoteResult}");
        }

        var answer = _peerConnection.createAnswer(null);
        await _peerConnection.setLocalDescription(answer);
        return answer;
    }

    public void SetRemoteAnswer(string sdpAnswer)
    {
        var result = _peerConnection.setRemoteDescription(new RTCSessionDescriptionInit
        {
            type = RTCSdpType.answer,
            sdp = sdpAnswer
        });

        if (result != SetDescriptionResultEnum.OK)
        {
            throw new InvalidOperationException($"Failed to set remote SDP answer: {result}");
        }
    }

    public void AddIceCandidate(RTCIceCandidateInit candidate)
    {
        _peerConnection.addIceCandidate(candidate);
    }

    public void SendEncodedVp8Frame(uint durationRtpUnits, byte[] vp8Sample)
    {
        if (_peerConnection.connectionState == RTCPeerConnectionState.connected)
        {
            _peerConnection.SendVideo(durationRtpUnits, vp8Sample);
        }
    }

    public void Dispose()
    {
        if (IsDataChannelOpen)
        {
            IsDataChannelOpen = false;
            OnDataChannelStateChanged?.Invoke(false);
        }
        _inputChannel?.close();
        _peerConnection.close();
        _peerConnection.Dispose();
    }
}
