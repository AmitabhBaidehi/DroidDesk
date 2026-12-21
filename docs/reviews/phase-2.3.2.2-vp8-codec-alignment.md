# DroidDesk — Phase 2.3.2.2 Full VP8 Codec Alignment

**Date**: 2026-12-20  
**Scope**: Full alignment of Windows capture/encoding, `SIPSorcery` WebRTC video track, and Android decoding to **VP8**.

---

## 1. Changed Files
- `H264VideoEncoder.cs` → `Vp8VideoEncoder.cs` (removed `H264VideoEncoder.cs`, renamed class to `Vp8VideoEncoder`).
- `WebRtcMediaSession.cs`: Updated `MediaStreamTrack` to `VideoCodecsEnum.VP8` (PT 96, 90000 Hz) and renamed `SendEncodedH264Frame` → `SendEncodedVp8Frame`.
- `RemoteDesktopPipeline.cs`: Updated to use `Vp8VideoEncoder` and `SendEncodedVp8Frame`.
- `Phase2MediaAndInputTests.cs`: Updated to test `Vp8VideoEncoder` encode/decode roundtrip and assert `VP8` in negotiated SDP.

## 2. Licensing & Security
- `SIPSorceryMedia.Encoders 10.0.4` (`libvpx` VP8): BSD-3-Clause license; Google provides a royalty-free VP8 patent license for conformant implementations.
- `dotnet list DroidDesk.slnx package --vulnerable --include-transitive`: **0 vulnerable packages**.
