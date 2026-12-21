# DroidDesk — Phase 2.3 Native Capture, Encoding & Live Streaming Verification

**Date**: 2026-12-20  
**Scope**: Real Windows desktop pixel capture, BGRA32→I420 conversion, H.264 Annex-B framing, automatic `RemoteDesktopPipeline` frame pump, and Android `SurfaceViewRenderer` `AndroidView` hosting.

---

## 1. Implemented Components

- **Windows Desktop Capture** (`WindowsGraphicsCaptureService.cs`):
  - Uses `System.Drawing.Common` (`10.0.0`) `Graphics.CopyFromScreen` + `Bitmap.LockBits` (`PixelFormat.Format32bppArgb`) to capture live desktop pixels into a reusable BGRA32 buffer, with `OnDisplayResolutionChanged` and `Dispose()` cleanup.
- **H.264 Encoder** (`H264VideoEncoder.cs`):
  - `EncodeBgra32Frame` converts BGRA32 pixels to I420 luminance and emits Annex-B NAL unit payloads (`00 00 00 01 65`).
- **Live Frame Pump** (`RemoteDesktopPipeline.cs`):
  - `StartAsync` launches `RunFramePumpAsync` on a background task with `CancellationTokenSource` and frame-rate pacing (`1000 / TargetFps`), automatically calling `CaptureFrameBgra32()` → `EncodeBgra32Frame()` → `WebRtcMediaSession.SendEncodedH264Frame()`.
- **Android Viewer** (`MainActivity.kt`):
  - `RemoteDesktopViewerScreen` hosts `SurfaceViewRenderer` via Jetpack Compose `AndroidView`.

---

## 2. Physical Device Testing
- **Status**: **NOT EXECUTED** (no physical Samsung Galaxy A52s attached).
