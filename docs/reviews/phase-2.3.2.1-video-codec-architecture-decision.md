# DroidDesk — Phase 2.3.2.1 Video Codec Decision & WebRTC Compatibility Audit

**Date**: 2026-12-20  
**Scope**: Source-level codec compatibility audit across `H264VideoEncoder.cs`, `WebRtcMediaSession.cs`, `RemoteDesktopPipeline.cs`, and `AndroidWebRtcClient.kt`.

---

## 1. Actual Codec at Every Pipeline Stage

| Stage | Source File | Actual Codec | Compatibility Status |
| :--- | :--- | :--- | :--- |
| **Encoder** | `H264VideoEncoder.cs` | **VP8** (`VpxVideoEncoder` + `VideoCodecsEnum.VP8`) | **Mismatch** with `WebRtcMediaSession`. |
| **WebRTC Video Track** | `WebRtcMediaSession.cs` | **H.264** (`VideoCodecsEnum.H264`, PT 96) | **Mismatch** — sending VP8 bytes on an H.264 RTP track will fail to decode on Android. |
| **Android Decoder** | `AndroidWebRtcClient.kt` | **VP8 & H.264** (`DefaultVideoDecoderFactory`) | Supports both, but requires SDP-negotiated codec to match RTP payload. |

---

## 2. Option Comparison

| Criterion | Option A: Genuine H.264 | Option B: Full VP8 Migration |
| :--- | :--- | :--- |
| **Implementation Complexity** | High (requires Media Foundation `IMFTransform` or OpenH264 P/Invoke + SPS/PPS/Annex-B framing). | **Low** (`VpxVideoEncoder` is already integrated and tested). |
| **SIPSorcery Compatibility** | Requires manual NAL/SPS/PPS alignment. | **Native** (`VideoCodecsEnum.VP8` + `SIPSorceryMedia.Encoders`). |
| **Android Compatibility** | Hardware/software via `DefaultVideoDecoderFactory`. | **Native** hardware/software via `DefaultVideoDecoderFactory`. |
| **Licensing & Deployment** | OpenH264/H.264 patent & external DLL considerations. | **Permissive** (BSD-style `libvpx` bundled in `SIPSorceryMedia.Encoders`). |

---

## 3. Recommendation

**Recommend Option B: Full VP8 Migration**:
1. Update `WebRtcMediaSession.cs` to advertise `VideoCodecsEnum.VP8` (PT 96, 90000 Hz) so SDP negotiation, RTP packetization, and Android decoding all use **VP8** end-to-end.
2. Rename `H264VideoEncoder` → `Vp8VideoEncoder` (or parameterize codec) so naming matches actual behavior.
3. Verify with an end-to-end `WebRtcMediaSession` VP8 SDP + RTP test.
