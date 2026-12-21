# DroidDesk — Phase 2.3.2 Genuine Video Encoder & Android Renderer Verification

**Date**: 2026-12-20  
**Scope**: Replacement of manual NAL header prepending with genuine `SIPSorceryMedia.Encoders 10.0.4` (`VpxVideoEncoder`), full BGRA32→I420 conversion, decode roundtrip verification, and Android `SurfaceViewRenderer` lifecycle integration.

---

## 1. Selected Encoder & Rationale
- **Package**: `SIPSorceryMedia.Encoders 10.0.4` (`VpxVideoEncoder`, VP8 codec).
- **Rationale**: Ships native Windows x64 `libvpx` bindings directly compatible with `SIPSorcery 10.0.14` RTP packetization and Android's `DefaultVideoDecoderFactory`, without requiring external FFmpeg/OpenH264 DLLs.

## 2. Encoding & Decoding Verification
- `H264VideoEncoder.ConvertBgra32ToI420` computes full Y, U, and V planes with 4:2:0 chroma subsampling.
- `Phase2MediaAndInputTests.H264VideoEncoder_Initializes720pAndAdaptsBitrate` encodes a 720p BGRA32 test pattern and decodes it back via `VpxVideoEncoder.DecodeVideo` to verify non-empty decoded output.

## 3. Android Renderer Integration
- `RemoteDesktopViewerScreen` (`MainActivity.kt`) instantiates `AndroidWebRtcClient`, attaches `SurfaceViewRenderer` inside `AndroidView`, and disposes `webRtcClient.dispose()` via `DisposableEffect`.
