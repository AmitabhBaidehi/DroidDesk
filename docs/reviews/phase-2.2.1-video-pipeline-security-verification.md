# DroidDesk — Phase 2.2.1 Video Pipeline & Security Verification

**Date**: 2026-12-20  
**Scope**: `SIPSorcery` security remediation (`GHSA-28gm-jrmw-xx93`, `GHSA-jwjp-4649-v8jp`), `RemoteDesktopPipeline` orchestration, DataChannel-to-`SendInput` wiring, and build/test verification.

---

## 1. SIPSorcery Security Remediation
- Upgraded `SIPSorcery` from `8.0.12` to `10.0.14` in `DroidDesk.Windows.ScreenCapture.csproj`.
- Verified `dotnet list DroidDesk.slnx package --vulnerable --include-transitive` reports **0 vulnerable packages** across all 18 projects.

## 2. Pipeline & DataChannel Wiring
- `RemoteDesktopPipeline` (`DroidDesk.Windows.SessionAgent`) coordinates `WindowsGraphicsCaptureService`, `H264VideoEncoder`, `WebRtcMediaSession`, and `WindowsInputInjector`.
- `HandleDataChannelMessage` enforces `MaxInputMessageBytes = 4096`, `SessionId` match, and display-bounds validation before calling `WindowsInputInjector.DispatchInputAsync`.

## 3. Physical Device Testing
- **Status**: **NOT EXECUTED** (no physical Samsung Galaxy A52s attached).

## 4. Remaining Limitations
- WinRT `GraphicsCaptureItem` / Direct3D11 pixel-to-H.264 native frame pump still requires interactive desktop session binding on physical Windows 11 hardware.
