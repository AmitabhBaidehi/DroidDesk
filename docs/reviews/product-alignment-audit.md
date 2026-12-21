# DroidDesk — Product Alignment Audit

**Date**: 2026-12-20  
**Scope**: Read-only source-code audit of end-to-end product alignment across Android, Windows Companion, ASP.NET Core Backend, and Windows Agent.

## Executive Summary
The **backend security, persistence, and native media primitives** exist and pass in-process `.NET` tests, but **end-to-end UI-to-Backend-to-Agent wiring** is incomplete in 4 critical workflows:
1. **Pairing**: `MainWindow.OnGeneratePairingCode` generates a local hex code without calling `/api/v1/devices/pair/challenge`; `MainViewModel.confirmPairing()` updates local state without calling `/api/v1/devices/register` or `/api/v1/devices/pair`.
2. **Monitoring**: `DroidDeskApiClient.getDeviceStatus` is implemented, but `MainViewModel` does not poll it yet.
3. **Remote Desktop**: `WebRtcMediaSession` (Windows) and `AndroidWebRtcClient` (Android) are implemented, but `MainViewModel.startRemoteSession` does not yet call `POST /api/v1/sessions` or SignalR `ControlPlaneHub`.
4. **Interactive Control**: `WindowsInputInjector` + `RemoteDesktopPipeline` DataChannel handler are implemented, but `RemoteDesktopViewerScreen` toolbar buttons (`Mouse`, `Keyboard`) are not yet wired to `AndroidWebRtcClient.sendInputJson`.
