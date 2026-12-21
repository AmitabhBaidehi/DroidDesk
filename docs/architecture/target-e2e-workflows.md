# DroidDesk — Target End-to-End Workflows

1. **Pairing**: `Windows Companion` → `AgentWorker` IPC → `POST /api/v1/devices/pair/challenge` → QR/Code → `Android` (`POST /register` + `POST /pair`) → `Windows` (`POST /pair/approve`) → `Android` (`GET /devices/{id}/status`).
2. **Monitoring**: `AgentWorker` (`SystemMonitorService`) → `POST /api/v1/devices/heartbeat` (every 30s) → `Android` (`DroidDeskApiClient.getDeviceStatus` polling).
3. **Remote Desktop**: `Android` (`POST /api/v1/sessions` + `GET /ice-servers`) → `SignalR ControlPlaneHub` (SDP Offer/Answer + ICE) → `WebRtcMediaSession` (WGC → VP8 → RTP) → `AndroidWebRtcClient` (`SurfaceViewRenderer`).
4. **Interactive Control**: `Android` touch/keyboard → `DataChannel` (`RemoteInputEventDto` JSON) → `RemoteDesktopPipeline` → `WindowsInputInjector` (`SendInput`).
