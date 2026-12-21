# Remote Desktop Architecture (Phase 2)

- **Capture**: `WindowsGraphicsCaptureService` runs in the interactive `SessionAgent` (never Session 0) and captures only during an active authorized session.
- **Encoding**: `H264VideoEncoder` targets 720p (`1280x720`) with adaptive FPS/bitrate and CPU fallback (no GPU hardware encoder assumed).
- **Transport**: WebRTC (DTLS-SRTP) with STUN/TURN (`coturn` compatible) via `/api/v1/sessions/{sessionId}/ice-servers` and SignalR `ControlPlaneHub`.
- **Input**: `WindowsInputInjector` validates active session ID and display bounds before dispatching mouse, scroll, or keyboard events.
