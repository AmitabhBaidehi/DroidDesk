# DroidDesk

[![Infrastructure Validation (Ubuntu 24.04)](https://github.com/AmitabhBaidehi/DroidDesk/actions/workflows/infrastructure-validation.yml/badge.svg)](https://github.com/AmitabhBaidehi/DroidDesk/actions/workflows/infrastructure-validation.yml)

**DroidDesk** is a self-hosted, security-first remote Windows PC management platform controlled from a native Android application. It combines WebRTC remote desktop streaming, interactive mouse/keyboard control, sandboxed file management, allowlisted remote commands, live Windows telemetry, and remote power management over ECDSA-authenticated SignalR relays and a prepared WireGuard + VPS infrastructure.

---

## Implementation Status

| Capability | Status | Verification Scope |
|---|---|---|
| **Device Identity, ECDSA Auth & Pairing** | Implemented | Automated tests + live BlueStacks ↔ Windows pairing |
| **Control Plane API & SignalR Hub** | Implemented | ASP.NET Core (.NET 10), SQLite WAL (schema v3), fail-closed device registration |
| **Remote Desktop Streaming (WebRTC + VP8)** | Implemented | Live `1280×720` (~11 FPS) video verified on BlueStacks ↔ `DESKTOP-EOHKDTB` (Windows Graphics Capture + D3D11/GDI32 capture pipeline) |
| **Interactive Remote Control (Mouse & Keyboard)** | Implemented | Normalized coordinate mapping, allowlisted actions, sequence validation, stuck-key cleanup; live BlueStacks E2E verified |
| **Secure Remote File Management (Relay Mode)** | Implemented | `SandboxedFileService` + chunked SignalR relay, SAF upload/download with SHA-256 verification; live BlueStacks E2E verified |
| **Remote Command Center** | Implemented | Strict allowlist (`AllowlistedCommandExecutor`), async `202 Accepted` + status polling + process-tree cancellation; live BlueStacks E2E verified |
| **Advanced System Monitoring & History** | Implemented | Win32 `GetSystemTimes`, per-core `NtQuerySystemInformation`, `GlobalMemoryStatusEx`, non-elevated `pdh.dll` disk I/O (MB/s & IOPS), network deltas, top processes, SQLite history chart (`15m/1h/24h`), 5s lifecycle-aware Android refresh; live BlueStacks E2E verified |
| **Remote Power Management** | Implemented | `lock`, `sleep`, `restart`, `shutdown`, `cancel_shutdown` with confirmation, countdown, ownership checks, truthful `ExecutionInitiated`/`Scheduled`/`Cancelled` states; safe `shutdown /s /t 30` → `/a` cancel verified live |
| **Windows Agent & Session Isolation** | Implemented | `DroidDesk.Windows.Service` + `DroidDesk.Windows.SessionAgent` + named-pipe IPC (`SecureNamedPipeIpc`) + DPAPI identity storage |
| **VPS & WireGuard Infrastructure** | Prepared & CI-Verified | Docker Compose (`droiddesk-api`, `caddy`, `coturn`), WireGuard templates (`10.66.0.0/24`), 7 bash scripts, UFW rules; **Ubuntu 24.04 GitHub Actions validation passing** |
| **Physical Android Device / WAN VPS Deployment** | Pending | Not yet deployed to a live external VPS or tested on physical mobile data |
| **Wake-on-LAN Home Gateway** | Contracts Only | Contracts in `WakeOnLanContracts.cs`; always-on LAN gateway deferred (public UDP 7/9 intentionally blocked) |
| **Destructive Power Completion (`lock`/`sleep`/uncancelled `restart`/`shutdown`)** | Deferred to Disposable Host | Automated tests pass; uncancelled power-off not run on active dev workstation |

---

## Architecture

```text
Android Client (Kotlin + Jetpack Compose + WebRTC + Android Keystore)
   │  ECDSA-signed HTTPS / SignalR WSS (device auth + replay protection)
   ▼
DroidDesk.Server.Api + ControlPlaneHub (.NET 10, SQLite WAL, Relay Mode)
   │  Authenticated persistent SignalR relay (zero API-host fallback)
   ├── File Relay      ──► SandboxedFileService (root-jailed, SHA-256)
   ├── Command Relay   ──► AllowlistedCommandExecutor (202 async + cancel)
   ├── Telemetry Relay ──► WindowsTelemetryCollector (Win32 + PDH)
   ├── Power Relay     ──► WindowsPowerExecutor (Win32 + shutdown.exe)
   └── WebRTC Signaling ◄──► VP8 Video + DataChannel Input (WGC/D3D11 + SendInput)
```

### Technology Stack

- **Windows Agent:** C#, .NET 10, Win32 (`GetSystemTimes`, `NtQuerySystemInformation`, `GlobalMemoryStatusEx`, `pdh.dll`, `user32.dll`, `powrprof.dll`), Windows Graphics Capture, Direct3D11, VP8 encoding, DPAPI, Named Pipe IPC, WPF Companion UI.
- **Backend / Control Plane:** ASP.NET Core (.NET 10), SignalR, SQLite (WAL mode, versioned migrations v1–v3), ECDSA device authentication middleware, non-replay nonces.
- **Android Client:** Kotlin, Jetpack Compose (Material 3 Aurora design system), MVVM (`ViewModel` + `StateFlow`), Coroutines, Android Keystore, Storage Access Framework (SAF), OkHttp, WebRTC.
- **Infrastructure:** Docker Compose v2, Caddy 2 (TLS + security headers), Coturn (STUN/TURN, `--no-cli`, `--no-loopback-peers`, `--no-multicast-peers`, UDP `49152–49252`), WireGuard (`10.66.0.0/24`), UFW, GitHub Actions (`ubuntu-24.04`).

---

## Repository Structure

```text
DroidDesk/
├── .github/workflows/
│   └── infrastructure-validation.yml   # Ubuntu 24.04 CI: bash -n, shellcheck, compose, caddy, WG
├── src/
│   ├── Windows/
│   │   ├── DroidDesk.Windows.Service/         # Session 0 Windows Worker Service
│   │   ├── DroidDesk.Windows.SessionAgent/    # Interactive session broker & relay handlers
│   │   ├── DroidDesk.Windows.Companion/       # WPF desktop companion UI
│   │   ├── DroidDesk.Windows.Core/            # DPAPI identity & secure named-pipe IPC
│   │   ├── DroidDesk.Windows.ScreenCapture/   # WGC/D3D11 capture, VP8 encoder, WebRTC media
│   │   ├── DroidDesk.Windows.Input/           # WindowsInputInjector (Win32 SendInput)
│   │   ├── DroidDesk.Windows.Files/           # SandboxedFileService (root jail, traversal guards)
│   │   ├── DroidDesk.Windows.Commands/        # AllowlistedCommandExecutor
│   │   ├── DroidDesk.Windows.Monitoring/      # WindowsTelemetryCollector & PdhDiskIoMonitor
│   │   └── DroidDesk.Windows.Contracts/       # Windows agent interfaces
│   ├── Server/
│   │   ├── DroidDesk.Server.Api/              # ASP.NET Core API, auth middleware, SQLite repos
│   │   ├── DroidDesk.Server.Signaling/        # ControlPlaneHub & relay coordinators
│   │   └── DroidDesk.Server.Contracts/        # Server interfaces
│   ├── Shared/
│   │   ├── DroidDesk.Contracts/               # Versioned v1 DTOs (files, commands, telemetry, power, WoL)
│   │   └── DroidDesk.Protocol/                # Protocol envelopes & shared helpers
│   └── Android/DroidDesk.Android/             # Native Kotlin + Jetpack Compose app
├── tests/
│   ├── Server/                                # Contract tests
│   ├── Security/                              # Auth & boundary tests
│   ├── Integration/                           # End-to-end API, relay & SQLite migration tests
│   └── Windows/                               # Input, files, commands, telemetry, power & relay tests
├── infrastructure/
│   ├── docker/                                # Dockerfile.server, docker-compose.yml, Caddyfile, .env.example
│   ├── wireguard/                             # Server & peer templates (no real private keys)
│   ├── scripts/                               # Preflight, WG setup/peer/revoke, UFW, health, backup
│   └── windows/                               # Windows Service install/uninstall scripts
└── docs/
    ├── architecture/                          # System, network, WebRTC, and Phase 11 WAN docs
    ├── decisions/                             # Architecture Decision Records (ADRs)
    ├── deployment/                            # VPS, WireGuard, TURN, Windows & Android guides
    └── reviews/                               # Phase-by-phase verification & security reports
```

---

## Security Design

- **ECDSA device authentication** on every API request and SignalR negotiation with replay-protected nonces.
- **Fail-closed SignalR hub**: device registration and all relay responses derive identity strictly from server-verified `AuthenticatedDeviceId`.
- **Zero API-host fallback**: in Relay mode, offline Windows Agents return `503 AGENT_OFFLINE` for files, commands, telemetry, and power actions.
- **Command & power allowlists**: no arbitrary shell strings or PowerShell scripts; explicit confirmation required for disruptive power actions; process-tree termination on command cancellation.
- **Sandboxed file access**: root-alias allowlist, canonical path validation, traversal and reparse-point escape rejection, temporary upload staging, SHA-256 verification.
- **Windows `shutdown.exe /a` honesty**: OS-level isolation against unrelated concurrent shutdowns is not provided by Windows; DroidDesk tracks per-session `OperationId`, ownership, and expiry and refuses blind cancellation after an Agent restart.
- **No committed secrets**: `.gitignore` excludes `.env`, `*.db*`, `*.pem`, `*.key`, `*.pfx`, `artifacts/`, and build outputs.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (targeting `net10.0` / `net10.0-windows10.0.19041.0`)
- [Java 17+](https://adoptium.net/) and Android SDK (for `src/Android/DroidDesk.Android`)
- Windows 10/11 (for running `SessionAgent` and Windows-specific tests)

---

## Build & Test

### .NET Solution (Windows Agent, Server API, Shared, Tests)

```powershell
dotnet restore DroidDesk.slnx
dotnet build DroidDesk.slnx
dotnet test DroidDesk.slnx --no-build
```

Latest verified suite: **95 passed, 0 failed** (`Server`: 2, `Security`: 8, `Integration`: 9, `Windows`: 76).

### Android Application

```powershell
cd src/Android/DroidDesk.Android
./gradlew assembleDebug testDebugUnitTest lint
```

### VPS Infrastructure Validation (Linux / CI)

The [Infrastructure Validation (Ubuntu 24.04)](.github/workflows/infrastructure-validation.yml) workflow runs automatically on pushes/PRs touching `infrastructure/`:

```bash
bash -n infrastructure/scripts/*.sh
shellcheck -S warning infrastructure/scripts/*.sh
DROIDDESK_DOMAIN=validation.invalid TURN_USERNAME=dummy TURN_CREDENTIAL=dummy \
  docker compose -f infrastructure/docker/docker-compose.yml config --quiet
DROIDDESK_DOMAIN=validation.invalid \
  caddy validate --config infrastructure/docker/Caddyfile --adapter caddyfile
```

---

## Key Documentation

- [Architecture Overview](docs/architecture/overview.md)
- [Phase 11 WAN Connectivity Architecture](docs/architecture/phase-11-wan-connectivity-architecture.md)
- [Live Remote Desktop Streaming E2E (Phase 10.1.10)](docs/reviews/phase-10.1.10-live-screen-streaming-e2e.md)
- [Live Interactive Control E2E (Phase 10.2.3)](docs/reviews/phase-10.2.3-live-interactive-control-e2e.md)
- [File Transfer E2E (Phase 10.3.5)](docs/reviews/phase-10.3.5-file-transfer-e2e.md)
- [Remote Command Center E2E (Phase 10.4 & 10.4.1)](docs/reviews/phase-10.4-remote-command-center-e2e.md)
- [Advanced Monitoring & Non-Elevated PDH Disk I/O E2E (Phase 10.5–10.5.2)](docs/reviews/phase-10.5-advanced-monitoring-e2e.md)
- [Remote Power Management & Safety Audit (Phase 10.6 & 10.6.1)](docs/reviews/phase-10.6-remote-power-management-e2e.md)
- [VPS & WireGuard Foundation (Phase 11.1 & 11.1.1)](docs/reviews/phase-11.1-vps-wireguard-foundation.md)
- [Linux CI Infrastructure Validation (Phase 11.1.2)](docs/reviews/phase-11.1.2-linux-ci-infrastructure-validation.md)

---

## Suggested GitHub Topics

`dotnet`, `csharp`, `aspnet-core`, `signalr`, `webrtc`, `android`, `kotlin`, `jetpack-compose`, `wireguard`, `remote-desktop`, `windows-service`, `self-hosted`, `sqlite`, `docker`

## Roadmap

- Live Ubuntu 24.04 VPS deployment & external-network Android ↔ Windows WAN E2E (Phase 11.2)
- Physical Android device verification over mobile data / TURN relay
- Always-on LAN Wake-on-LAN Gateway (`10.66.0.30/32`)
- Controlled power-cycle testing (`lock`, `sleep`, uncancelled `restart`/`shutdown`) on a disposable Windows VM
