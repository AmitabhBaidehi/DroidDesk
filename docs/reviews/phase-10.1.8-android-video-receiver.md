# DroidDesk Phase 10.1.8 — Android Video Receiver Hardening & Diagnostics

**Date**: 2026-12-21  
**Scope**: Hardened `AndroidWebRtcClient.kt` video track attachment, single-init `SurfaceViewRenderer` lifecycle, and genuine `VideoSink` frame statistics.

---

## 1. Implementation Changes
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/webrtc/AndroidWebRtcClient.kt`:
  - Added `isRendererInitialized` guard in `attachRenderer()` so `SurfaceViewRenderer.init(...)` is called once.
  - Added `attachTrack(track)` with `attachedVideoTrack === track` guard to prevent duplicate `VideoSink` attachment.
  - Added `frameCountingSink` (`VideoSink`) tracking `receivedFrameCount`, `lastFrameWidth`, `lastFrameHeight`, and `lastFrameTimestampMs` from actual incoming `VideoFrame`s before forwarding to `renderer?.onFrame(frame)`.

## 2. Build & Test Results
- **Android**: `.\gradlew.bat assembleDebug testDebugUnitTest lint --no-daemon` — **PASS** (`BUILD SUCCESSFUL`).
- **.NET**: `dotnet test DroidDesk.slnx` — **35/35 Passed**.

## 3. Remaining Blockers
- Physical Samsung Galaxy A52s (or `coturn` TURN relay) is required to verify live remote VP8 frame reception over LAN/WAN.
