# DroidDesk — Phase 8 Physical End-to-End Test Plan

**Date**: 2026-12-20  
**Target Environment**: Windows 11 Host PC + Samsung Galaxy A52s + Self-Hosted Backend

## Test Areas
- **A. Installation & Pairing**: `install-service.ps1`, `SessionAgent` interactive launch, `Companion` tray, Android APK install, QR pairing.
- **B. Monitoring**: Live CPU, RAM, disk, OS version, online/offline status, heartbeat.
- **C. Remote Desktop**: WinRT Graphics Capture → BGRA32 → VP8 → WebRTC → Android `SurfaceViewRenderer`.
- **D. Interactive Control**: Touch-to-mouse, clicks, scroll, keyboard, unauthorized input rejection.
- **E. Connectivity & Recovery**: Same Wi-Fi, mobile data (STUN/TURN), background/foreground, reconnect.
- **F. Security**: Device revocation, unauthorized session, replay rejection, Named Pipe IPC.
- **G. Files, Commands & Power**: Sandboxed files, allowlisted commands, lock/restart/shutdown.
