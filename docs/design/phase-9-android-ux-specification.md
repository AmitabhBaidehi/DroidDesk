# DroidDesk Phase 9 — Android UX Specification (Vibrant Aurora)

**Platform**: Kotlin + Jetpack Compose (Material 3 + Custom Aurora Tokens)  
**Navigation**: Single-activity `DroidDeskScreen` state machine + bottom navigation (`Home`, `Devices`, `Sessions`, `Settings`) on top-level tabs.

---

## 1. Visual Direction per Screen
- **Splash & Onboarding**: Deep midnight/lavender-tinted canvas with Aurora hero illustration and crisp typography.
- **Home & Workstation Dashboard**: Focal **Workstation Hero Card** (Aurora gradient, live status pill, `Connect` CTA) above colorful **CPU (Cobalt)**, **RAM (Violet)**, and **Disk (Cyan)** metric cards, followed by distinct **Files**, **Commands**, and **Power** action tiles.
- **Remote Desktop**: Fullscreen `SurfaceViewRenderer` with translucent dark glass HUD (`Mouse`, `Keyboard`, `Display`, `Disconnect`).
- **Settings**: Light / Dark / System theme selector with live preview, security status badge, and diagnostics.

---

## 1. Screen Hierarchy & Flows

1. **Splash (`SplashScreen`)**: Branded logo, checks persisted `android_device_id` & `paired_target_device_id`. Routes to `DeviceDashboard` (if paired), `WelcomePairing` (if onboarded), or `Onboarding`.
2. **Onboarding (`OnboardingScreen`)**: 3-step value proposition + "Skip / I already have an account".
3. **Welcome / Home (`HomeScreen`)**:
   - *Empty*: "No workstation paired yet" + `Add Workstation` CTA.
   - *Paired*: Workstation card with online badge, quick `Connect` and `Details` actions.
4. **Add Workstation (`PairingMethodScreen`)**: `Scan QR Code` (CameraX/MLKit) or `Enter Pairing Code` (6-digit).
5. **QR Scanner (`QrScannerScreen`)**: Camera preview + permission rationale + fallback to Manual Pairing.
6. **Manual Pairing (`ManualPairingScreen`)**: 6-digit code input + Control Plane URL + inline validation.
7. **Pairing Confirmation (`PairingConfirmationScreen`)**: Displays resolved `targetDeviceName`, `targetDeviceId`, expiry, and `Confirm & Pair`.
8. **Workstation Dashboard (`DeviceDashboardScreen`)**: Live CPU, RAM, Disk cards, `Connect` (Remote Desktop), `Files`, `Commands`, `Power`, `Details`.
9. **Workstation Details (`DeviceDetailsScreen`)**: OS version, agent version, Device ID, Unpair/Revoke action (with confirmation).
10. **Remote Desktop (`RemoteDesktopViewerScreen`)**: Fullscreen `SurfaceViewRenderer`, connection status pill, **functional** HUD toolbar (`Mouse`, `Keyboard`, `Display`, `Disconnect`).
11. **File Manager (`FileManagerScreen` — New)**: Directory breadcrumb, file list (`SandboxedFileService`), upload/download progress, error/empty states.
12. **Command Center (`CommandCenterScreen` — New)**: Allowlisted command chips (`AllowlistedCommandExecutor`), execution output console, timeout/error feedback.
13. **Power Controls (`PowerControlsScreen` — New)**: `Lock`, `Sleep`, `Restart`, `Shutdown`, `Wake-on-LAN` — all destructive actions require confirmation dialog.
14. **Sessions (`SessionsScreen`)**: Active/recent remote sessions.
15. **Settings (`SettingsScreen`)**: Light/Dark/System theme selector, Control Plane URL, Security (ECDSA P-256 / Keystore status), Diagnostics link, About.
16. **Connection Diagnostics (`ConnectionStatusScreen`)**: Live ping to `/api/v1/health/ready`, SignalR status, ICE/TURN status.
