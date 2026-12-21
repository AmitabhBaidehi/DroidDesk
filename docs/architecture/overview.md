# DroidDesk Architecture Overview

## 1. Purpose
DroidDesk is a self-hosted, security-first remote PC management platform enabling an Android client to monitor, manage, and control a Windows PC over a private WireGuard mesh and WebRTC media plane.

## 2. Phase 0 Status vs. Planned Functionality

| Capability | Phase 0 Status | Planned Phase |
| :--- | :--- | :--- |
| Repository & project skeletons | **Implemented** | Phase 0 |
| Versioned API contracts & JSON schemas | **Implemented** | Phase 0 |
| Security & Windows capability interfaces | **Implemented** | Phase 0 |
| ASP.NET Core Web API + SignalR hub skeleton | **Implemented** | Phase 0 |
| Android Kotlin/Compose starter + Keystore | **Implemented** | Phase 0 |
| Device pairing & SQLite persistence | Planned | Phase 1 |
| WireGuard & VPS relay integration | Planned | Phase 2 |
| WebRTC desktop capture & input injection | Planned | Phase 3 |
| Wake-on-LAN home gateway | Planned | Phase 4 |

## 3. High-Level Topology
- **Android Client** (`DroidDesk.Android`): Connects via TLS 1.3 / WireGuard to the self-hosted Control Plane API and SignalR hub.
- **Control Plane Server** (`DroidDesk.Server.Api`, `DroidDesk.Server.Signaling`): Authenticates devices, manages pairing/revocation, and relays WebRTC signaling.
- **Windows Agent** (`DroidDesk.Windows.Service`): Runs as a minimal-privilege Windows Service, isolating Session 0 from interactive user-session capabilities (`DroidDesk.Windows.SessionAgent`).
