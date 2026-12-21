# DroidDesk Phase 9 — Implementation Roadmap

**Date**: 2026-12-20  
**Baseline**: Phases 0–8.3.2 complete (Identity & Pairing E2E verified on BlueStacks + Windows Companion; 35/35 `.NET` tests & Android unit tests passing).

---

## Workstream Sequence (Dependency-Ordered)

1. **Phase 9.2 — Design System & Component Refactor (Android + Windows)**
   - *Scope*: Centralize `Theme.kt` tokens, extract reusable Compose cards/buttons/state views, remove `onClick = {}` placeholders.
   - *Acceptance*: Light & Dark themes verified on BlueStacks; zero decorative buttons.
2. **Phase 9.3 — Remote Desktop & Interactive Control Integration**
   - *Scope*: Wire `ControlPlaneHub` (SignalR) ↔ `AndroidWebRtcClient` ↔ `RemoteDesktopPipeline` (`VP8` + `SendInput`) and `RemoteDesktopViewerScreen` HUD.
   - *Acceptance*: Live Windows desktop frames rendered on Android; touch/keyboard input verified.
3. **Phase 9.4 — File Manager, Command Center & Power Controls UI**
   - *Scope*: Build `FileManagerScreen`, `CommandCenterScreen`, `PowerControlsScreen` wired to existing `DroidDeskApiClient` & `MainViewModel` methods.
   - *Acceptance*: File list/download, allowlisted command execution, and power confirmation dialogs verified E2E.
4. **Phase 9.5 — Windows Companion Product Polish**
   - *Scope*: Replace developer-facing diagnostics with guided service recovery, add Connected Devices revocation UI.
   - *Acceptance*: Companion builds and passes UI/integration checks.
5. **Phase 9.6 — Physical Device & VPS/TURN Acceptance (Phase 8)**
   - *Scope*: Windows 11 PC + Samsung Galaxy A52s over LAN and mobile data (`coturn`/WireGuard/Caddy).
   - *Acceptance*: Full E2E sign-off.
