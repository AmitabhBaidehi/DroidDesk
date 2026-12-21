# DroidDesk — End-to-End Integration Gap Matrix

| Feature | Classification | UI / Client | Backend / Signaling | Windows Agent / Native |
| :--- | :--- | :--- | :--- | :--- |
| **Device Pairing** | **B (Implemented, Not Integrated)** | `MainViewModel.confirmPairing` (local state); `MainWindow.OnGeneratePairingCode` (local hex) | `/api/v1/devices/register`, `/pair/challenge`, `/pair`, `/pair/approve` (**Implemented & Tested**) | `WindowsDeviceIdentityService` + DPAPI (**Implemented**) |
| **System Monitoring** | **B (Implemented, Not Integrated)** | `DroidDeskApiClient.getDeviceStatus` (**Implemented**, not polled by `MainViewModel`) | `POST /heartbeat`, `GET /devices/{id}/status` (**Implemented & Tested**) | `SystemMonitorService` + `AgentWorker` (**Implemented**) |
| **Remote Desktop (VP8/WebRTC)** | **B (Implemented, Not Integrated)** | `AndroidWebRtcClient` + `SurfaceViewRenderer` (**Implemented**, not wired to SignalR) | `POST /sessions`, `ControlPlaneHub` (**Implemented & Tested**) | `WindowsGraphicsCaptureService` + `Vp8VideoEncoder` + `WebRtcMediaSession` (**Implemented**) |
| **Interactive Control** | **B (Implemented, Not Integrated)** | `RemoteDesktopViewerScreen` buttons (`onClick = {}`) | DataChannel direct P2P | `WindowsInputInjector` (`SendInput`) + `RemoteDesktopPipeline` (**Implemented**) |
| **Files / Commands / Power / WoL** | **C (Partially Implemented)** | Not in Android UI | Contracts defined (`FileContracts`, `CommandContracts`, `WakeOnLanContracts`) | `SandboxedFileService`, `AllowlistedCommandExecutor` (**Implemented**) |
