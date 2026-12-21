# Phase 10.1.10 — Live Remote Desktop Screen Streaming E2E

## Final Status: **PASS**
Real Windows desktop video is streaming live inside the DroidDesk Android Remote Desktop Viewer on BlueStacks (`127.0.0.1:6610`, `SM_S942B`) over a connected WebRTC PeerConnection with VP8 encoding, `ICE COMPLETED`, `DataChannel OPEN`, and **364+ continuously rendered 1280×720 frames**.

## 1. All 9 Root Causes Identified & Fixed
1. **`SessionAgent/Program.cs`**: `pipeline.StartAsync(30, ...)` passed `monitorIndex = 30` instead of `0`, and `using var pipeline` inside `Task.Run` disposed the pipeline immediately after returning.
   - **Fix**: Held `activePipeline` at outer scope and called `StartAsync(monitorIndex: 0, cts.Token)`.
2. **`SessionAgent/Program.cs`**: Windows was not sending its local ICE candidates back over SignalR and configured no STUN server.
   - **Fix**: Wired `activeMedia.OnIceCandidateGenerated` to send `"ice"` messages over SignalR and added `stun:stun.l.google.com:19302` (plus optional `DROIDDESK_TURN_*` env vars).
3. **`AndroidWebRtcClient.kt`**: No `RECV_ONLY` video transceiver / `OfferToReceiveVideo = true`, and missing `onTrack` callback.
   - **Fix**: Added `RtpTransceiverDirection.RECV_ONLY` video transceiver, `OfferToReceiveVideo = true` constraint, `onTrack`, diagnostic logging (`DroidDeskWebRTC`), and throttled `onVideoFrameStats`.
4. **`MainActivity.kt` (`RemoteDesktopViewerScreen`)**: Created a duplicate `ControlPlaneSignalingClient` and called `startPeerConnection(emptyList())`, wiping out `MainViewModel`'s PeerConnection.
   - **Fix**: Removed the duplicate signaling client and wired ICE candidates through `viewModel.sendLocalIceCandidate(ice)`.
5. **`MainActivity.kt`**: Hardcoded green `StatusOnline` dot regardless of real PeerConnection or video frame state.
   - **Fix**: Status pill now turns green (`Live • WxH • Nf`) **only** when `connectionState == Connected && receivedFrames > 0`.
6. **`DroidDeskApiClient.kt`**: `createRemoteSession` sent `"targetDeviceId"` instead of required `"targetWindowsDeviceId"`, causing HTTP `500`.
   - **Fix**: Changed JSON field to `"targetWindowsDeviceId"` → `201 Created`.
7. **`ControlPlaneSignalRClient.kt`**: Connected to `/hubs/control-plane` (missing `/api/v1`) without ECDSA P-256 auth headers, causing HTTP `401` on `/negotiate`.
   - **Fix**: Changed URL to `/api/v1/hubs/control-plane`, added `com.squareup.okhttp3:okhttp:4.12.0` to `app/build.gradle.kts`, and signed every outbound SignalR request with fresh nonce/timestamp/SHA-256 ECDSA P-256 headers.
8. **`AndroidWebRtcClient.kt` (Native `SIGABRT`)**: Inside `object : PeerConnection.Observer`, `override fun onIceCandidate(candidate)` called `onIceCandidate(candidate)` recursively instead of the constructor lambda → `StackOverflowError` inside JNI → `SIGABRT`.
   - **Fix**: Renamed constructor parameter to `onLocalIceCandidate`.
9. **`WindowsGraphicsCaptureService.cs`**: WinRT `InitializeWgc` failed with `ArgumentException: Value does not fall within the expected range.` in the SessionAgent console process, leaving `captured=0`.
   - **Fix**: Added a real-desktop GDI32 `StretchBlt` + `GetDIBits` BGRA32 fallback when WGC initialization throws `ArgumentException` or `COMException`.

## 2. Live SDP, ICE & Frame Evidence
- **Session ID**: `5b4ac26d-9c80-4b74-8e43-1332c471ae31` (`DESKTOP-EOHKDTB`, `73138b55-b2d3-4a10-a278-4beeafb7c54f`)
- **SDP Offer**: `len=3707`, `hasVideo=true`, `hasVP8=true`
- **SDP Answer**: `len=1060`, `hasVideo=true`, `hasVP8=true`
- **Android ICE/WebRTC States**:
  - `14:57:47.439` Signaling: `STABLE`
  - `14:57:47.441` `onTrack` / `onAddTrack` video track received (`85c4d8d0-61c2-448c-b28a-c9b8045827c1`)
  - `14:57:47.566` PeerConnection: `CONNECTED` | ICE: `CONNECTED`
  - `14:57:47.567` ICE: `COMPLETED`
  - `14:57:47.659` DataChannel: `OPEN`
- **Windows Capture / VP8 Transmit Stats (`session-agent.log`)**:
  - `captured=21 transmitted=21 webrtc=connected`
  - `captured=106 transmitted=106 webrtc=connected`
  - `captured=273 transmitted=273 webrtc=connected`
  - `captured=359 transmitted=359 webrtc=connected`
- **Android Received Frame Stats (`DroidDeskWebRTC` logcat)**:
  - `14:57:47.839` `Video frame #1 (1280x720)`
  - `14:57:57.193` `Video frame #100 (1280x720)`
  - `14:58:18.063` `Video frame #320 (1280x720)`
  - `14:58:22.241` `Video frame #364 (1280x720)` (~11 FPS continuous)

## 3. Screenshots & Logs
Stored in `artifacts/e2e-10.1.10/`:
- `01_live_desktop.png` — Honest red `Connection failed` state before `targetWindowsDeviceId` fix
- `06_live_windows_desktop.png` — Live Windows desktop rendered at `1280x720` (`Live • 1280x720 • 89f`)
- `07_live_windows_updated.png` — Continuous updated live desktop frame (`> 360f`)
- `session-agent.log` — Live Windows SDP, ICE, capture & VP8 stats

## 4. Remaining Notes
- File Management E2E (`Phase 10.3.4` / `10.3.5`) was **not modified** and remains intact.
- For WAN/cross-NAT deployments outside local STUN-reachable networks, `DROIDDESK_TURN_URL` / `DROIDDESK_TURN_USER` / `DROIDDESK_TURN_PASS` can be configured for TURN relay.
- Frame rate (~11 FPS) can be optimized further in a future performance pass (e.g., dedicated WGC root-cause fix / SIMD BGRA→I420 conversion).
