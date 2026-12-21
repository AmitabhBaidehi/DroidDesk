# DroidDesk — Phase 2.3.1 H.264 Encoder & Native Capture Correctness Audit

**Date**: 2026-12-20  
**Scope**: Strict source-code-level audit of `H264VideoEncoder`, `WindowsGraphicsCaptureService`, `RemoteDesktopPipeline`, and Android `SurfaceViewRenderer` integration.

---

## 1. Component Audit Matrix

| Component | Source File & Method | Actual Mechanism | Classification | Remaining Limitations |
| :--- | :--- | :--- | :--- | :--- |
| **H.264 Encoder** | `H264VideoEncoder.cs` (`EncodeBgra32Frame`) | Converts BGRA32 to Y-plane luminance and manually prepends `00 00 00 01 65` + raw Y bytes. | **FAIL** | Does **not** use Media Foundation, OpenH264, or any real H.264 encoder; does not generate SPS/PPS or decodable H.264 bitstreams. |
| **Windows Capture** | `WindowsGraphicsCaptureService.cs` (`CaptureFrameBgra32`) | Uses GDI `Graphics.CopyFromScreen` + `Bitmap.LockBits` (`System.Drawing.Common`). | **PARTIAL** | Captures real unlocked desktop pixels, but is **not** WinRT `GraphicsCaptureItem` / Direct3D11; higher CPU overhead. |
| **Live Frame Pump** | `RemoteDesktopPipeline.cs` (`RunFramePumpAsync`) | Background loop with `CancellationTokenSource`, frame pacing (`1000 / TargetFps`), and `Dispose()`. | **PARTIAL** | Loop, cancellation, and pacing are real, but it feeds non-decodable `H264VideoEncoder` output into `SendEncodedH264Frame`. |
| **Android Viewer** | `MainActivity.kt` (`RemoteDesktopViewerScreen`) & `AndroidWebRtcClient.kt` | `AndroidView` instantiates `SurfaceViewRenderer`, but `attachRenderer` / `dispose` are not wired in the composable. | **PARTIAL** | `AndroidWebRtcClient.attachRenderer` is implemented, but not yet bound to `RemoteDesktopViewerScreen` lifecycle. |

---

## 2. Test Separation & Physical Testing

- **Unit / Native Component Tests**: 24/24 `.NET` tests and Android `testDebugUnitTest` + `lint` pass, but `H264VideoEncoder` tests only check Annex-B header bytes (`00 00 00 01 65`), not FFmpeg/ffprobe decodability.
- **Real H.264 Decode Tests**: **NOT IMPLEMENTED** (cannot pass until a genuine H.264 encoder such as `SIPSorceryMedia.Encoders` / OpenH264 or Media Foundation is integrated).
- **Physical Device Tests**: **NOT EXECUTED**.

---

## 3. Recommended Remediation

1. Integrate a genuine H.264 encoder (`SIPSorceryMedia.Encoders` / OpenH264 or Windows Media Foundation `IMFTransform`) and validate output with `ffprobe` / `ffmpeg`.
2. Wire `AndroidWebRtcClient.attachRenderer` and `DisposableEffect` cleanup into `RemoteDesktopViewerScreen`.
3. Upgrade `WindowsGraphicsCaptureService` from GDI `CopyFromScreen` to WinRT `GraphicsCaptureItem` + Direct3D11 for hardware-accelerated capture.
