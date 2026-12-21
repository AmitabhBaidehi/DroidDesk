# DroidDesk — Full Product Completion Roadmap

**Date**: 2026-12-20  
**Current Baseline**: Phases 0–2.4 complete (`.NET 10` backend/Windows agent + `SIPSorcery 10.0.14` + `SIPSorceryMedia.Encoders 10.0.4` VP8 + `Vortice.Direct3D11 3.6.2` WinRT WGC + Win32 `SendInput` + Android `stream-webrtc-android 1.3.8`; 24/24 `.NET` tests passing, Android debug APK/unit tests/lint passing).  
**Strategy**: Complete all productization, UI/UX, packaging, and security hardening (Phases 3–7) before executing final physical device testing (Phase 8).

---

## Phase 3: Professional UI/UX and Branding
- **Objectives**: Establish a cohesive, commercial-grade DroidDesk visual identity across Android and Windows.
- **Existing Implementation**: Basic Material 3 Compose screens (`MainActivity.kt`) and `MainViewModel.kt`; no Windows tray UI.
- **Missing Functionality**:
  - **Android**: Custom adaptive launcher icon, splash screen, unified Material 3 dark/light theme & typography, polished Onboarding/QR Pairing, Device Dashboard (live CPU/RAM/Disk cards), Device Details, Remote Desktop Viewer (fullscreen/landscape, zoom/pan, HUD overlay), Connection Diagnostics, Settings, About/Version screen, and consistent loading/empty/error states.
  - **Windows**: System tray application (status icon, pairing QR dialog, active remote session indicator + one-click local disconnect, settings/diagnostics window, toast notifications).
- **Acceptance Criteria**: Zero placeholder screens; dark/light themes; accessible touch targets (≥48dp); Android lint & unit tests pass; Windows tray builds and runs cleanly.

## Phase 4: Windows Agent Productization
- **Objectives**: Production-ready Windows Service + interactive `SessionAgent` lifecycle.
- **Existing Implementation**: `DroidDesk.Windows.Service` (`AgentWorker`), `SessionBroker`, `DpapiSecretStore`, `RemoteDesktopPipeline`.
- **Missing Functionality**: Service recovery options, active console session detection (`WTSGetActiveConsoleSessionId`) to spawn/supervise `SessionAgent` in the user's interactive session, graceful shutdown, structured file/EventLog logging, and configuration management.
- **Acceptance Criteria**: Service survives user lock/unlock and restarts; Session 0 never attempts interactive capture; automated tests pass.

## Phase 5: Backend and Self-Hosted Deployment
- **Objectives**: Production-hardened ASP.NET Core backend & VPS deployment.
- **Existing Implementation**: `DroidDesk.Server.Api` with SQLite (`SqliteDbFactory`), `DeviceAuthMiddleware`, `SessionManagerService`, `ControlPlaneHub`.
- **Missing Functionality**: Automated schema migration runner, SQLite backup/restore scripts, HTTPS/TLS 1.3 reverse-proxy (Caddy/Nginx) & `coturn` TURN server Docker Compose manifests, `/health/ready` & `/health/live` checks, and operational runbooks.
- **Acceptance Criteria**: `docker compose` stack starts cleanly; no unauthenticated management endpoints; `dotnet list package --vulnerable` reports 0 vulnerabilities.

## Phase 6: Release Engineering and Installers
- **Objectives**: Repeatable, signed release artifacts for Android, Windows, and Server.
- **Missing Functionality**:
  - **Android**: Release `buildTypes` (R8/ProGuard, keystore signing via env vars—never committed), versionCode/versionName automation.
  - **Windows**: MSI/WiX or Inno Setup installer registering `DroidDeskAgent` service, configuring firewall/DPAPI directories, clean upgrade & uninstall.
  - **Server**: Self-contained deployment bundle + `.env.example` + DB init script.
- **Acceptance Criteria**: Clean install, upgrade, and uninstall verified; zero secrets committed.

## Phase 7: Final Security and Quality Audit
- **Objectives**: Full pre-release security & quality gate across all components.
- **Scope**: Device identity, ECDSA P-256 auth, nonce replay, pairing, session authorization, WebRTC DTLS-SRTP, `SendInput` bounds, DPAPI/Keystore, NuGet/Gradle vulnerability scans, and resource disposal.
- **Acceptance Criteria**: Zero Critical/High findings; 100% automated tests passing.

## Phase 8: Physical End-to-End Testing
- **Objectives**: Execute full physical hardware verification on Windows 11 PC + Samsung Galaxy A52s.
- **Status**: **NOT EXECUTED** (deferred until Phases 3–7 are complete).
- **Scope**: Same Wi-Fi, mobile data, STUN/TURN relay, live VP8 desktop streaming, mouse/keyboard `SendInput`, reconnection, and installer upgrade/uninstall.

---

## Detailed Phase 3 Implementation Plan (Awaiting Approval)
1. **Design System**: Define `DroidDeskTheme` (Material 3 light/dark color schemes, typography, spacing) in `ui/theme/Theme.kt`.
2. **Android Branding & Screens**: Add adaptive launcher icon, splash screen, and polish all 8 screens (`WelcomePairing`, `QrScanner`, `PairingConfirmation`, `DeviceDashboard`, `DeviceDetails`, `RemoteDesktopViewer`, `ConnectionStatus`, `Settings` + `About`).
3. **Windows System Tray**: Add a lightweight Windows tray companion (`DroidDesk.Windows.Tray` or `SessionAgent` tray host) showing connection/pairing status, active remote session indicator, and instant local disconnect.
4. **Verification**: Run `.\gradlew.bat assembleDebug testDebugUnitTest lint --no-daemon` and `dotnet build` / `dotnet test`.
