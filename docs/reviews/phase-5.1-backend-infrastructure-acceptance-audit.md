# DroidDesk — Phase 5.1 Backend & Self-Hosted Infrastructure Acceptance Audit

**Date**: 2026-12-20  
**Scope**: Read-only audit of `DroidDesk.Server.Api`, `DroidDesk.Server.Signaling`, SQLite persistence, WireGuard, `coturn`, and Docker Compose templates. No source code or configuration was modified.

---

## 1. Acceptance Matrix

| Area | Source / Config Inspected | Classification | Findings |
| :--- | :--- | :--- | :--- |
| **ASP.NET Core Backend** | `Program.cs`, `DeviceAuthMiddleware.cs`, `DeviceSecurityServices.cs` | **PASS** | ECDSA P-256 auth, `AuthNonces` replay protection, rate limiting (120/min), security headers, `/health/live`, `/health/ready` all implemented. |
| **SQLite Persistence** | `SqliteDbFactory.cs`, `SqliteDeviceRepository.cs`, `SessionManagerService.cs` | **PARTIAL** | `SchemaVersion` v1 + WAL + transactional writes exist; incremental `v1 -> v2` upgrade migrations and automated backup/restore scripts are not yet implemented. |
| **SignalR Signaling** | `ControlPlaneHub.cs` | **PARTIAL** | Relays `SignalingMessageDto` to session groups, but does not yet enforce session-ownership/authorization inside `JoinSessionAsync`. |
| **WireGuard** | `infrastructure/wireguard/wg0.conf.template` | **PARTIAL (Template Only)** | Configuration template exists; backend does not dynamically manage WireGuard peers (`wg set`). |
| **TURN / coturn** | `docker-compose.yml`, `Program.cs` (`/ice-servers`) | **PASS (Config + Endpoint)** | `coturn` configured with `--lt-cred-mech`; `/ice-servers` serves STUN/TURN to authenticated callers. |
| **Docker & VPS** | `Dockerfile.server`, `docker-compose.yml`, `Caddyfile`, `.env.example` | **PASS (Templates)** | Live VPS deployment is **NOT EXECUTED**. |

---

## 2. Recommendation

**APPROVE PHASE 6** (Release Engineering & Installers), with SignalR `JoinSessionAsync` ownership validation and SQLite backup script recommended for hardening.
