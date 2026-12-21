# DroidDesk

DroidDesk is a self-hosted, security-first remote PC management platform.

## Product Vision

DroidDesk enables secure remote management of Windows PCs from an Android device over a self-hosted control plane and WireGuard private network, with WebRTC-based remote desktop streaming.

Planned capabilities:
- Remote desktop viewing (WebRTC)
- Mouse and keyboard control
- Scoped PowerShell terminal
- Sandboxed file browsing and transfer
- CPU, RAM, disk, and process monitoring
- Power operations (shutdown, restart, lock, sleep)
- Wake-on-LAN through an always-on home gateway
- Remote access through the internet (WireGuard + VPS relay)

> **Current Status (Phase 0)**: Repository foundation, architecture documentation, versioned API contracts, security interfaces, buildable .NET 10 skeletons, and Android starter project. WebRTC, WireGuard, and desktop capture are **not** implemented in Phase 0.

## Architecture Overview

- **Windows Agent** (`src/Windows/`): .NET 10 Worker Service (`DroidDesk.Windows.Service`) with Session 0 isolation (`DroidDesk.Windows.SessionAgent`) and modular capabilities behind interfaces.
- **Backend** (`src/Server/`): ASP.NET Core Web API (`DroidDesk.Server.Api`) and SignalR control-plane signaling (`DroidDesk.Server.Signaling`) with SQLite persistence.
- **Android App** (`src/Android/DroidDesk.Android/`): Native Kotlin + Jetpack Compose application using MVVM, Coroutines, Flow, and Android Keystore.
- **Shared Contracts** (`src/Shared/`): Versioned API DTOs (`DroidDesk.Contracts`) and protocol/envelope definitions (`DroidDesk.Protocol`).

See [docs/architecture/overview.md](docs/architecture/overview.md) for details.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (or .NET 11 SDK targeting `net10.0`)
- [Java 17+](https://adoptium.net/) and Android SDK (for `src/Android/DroidDesk.Android`)

## Repository Structure

```text
DroidDesk/
├── src/
│   ├── Windows/          # Windows Agent projects (.NET 10)
│   ├── Server/           # ASP.NET Core API & SignalR signaling (.NET 10)
│   ├── Shared/           # Versioned contracts & protocol (.NET 10)
│   └── Android/          # Kotlin + Jetpack Compose app
├── tests/                # Unit, Integration, Security, and Android tests
├── infrastructure/       # Docker, WireGuard, deployment, monitoring configs
├── docs/                 # Architecture, API, Security, and ADRs
└── scripts/              # Build and verification scripts
```

## Build & Test Instructions

### .NET (Windows Agent, Server, Shared, Tests)

```powershell
dotnet restore
dotnet build
dotnet test
```

### Android

```powershell
cd src/Android/DroidDesk.Android
./gradlew assembleDebug lint testDebugUnitTest
```
