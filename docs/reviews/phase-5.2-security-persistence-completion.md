# DroidDesk — Phase 5.2 Security, Persistence & WireGuard Completion

**Date**: 2026-12-20  
**Scope**: Closing Phase 5.1 findings (`ControlPlaneHub` session-ownership enforcement, `v1 -> v2` SQLite migrations, WAL-safe `VACUUM INTO` backup, and `WireGuardPeerService`).

## Implemented Changes
- **SignalR Session Authorization** (`ControlPlaneHub.cs`, `SessionManagerService.cs`, `ISessionAuthorizationService`):
  - `JoinSessionAsync` and `SendSignalingMessageAsync` verify active, unexpired session participation and non-revoked device status via `IsDeviceAuthorizedForSessionAsync`, logging `signaling.join_denied` / `signaling.access_denied` on rejection.
- **SQLite Migrations & Backup** (`SqliteDbFactory.cs`):
  - Added transactional `v1 -> v2` migration (`WireGuardPeers` table + `SchemaVersion = 2`) and WAL-safe `BackupDatabaseAsync` (`VACUUM INTO`).
- **WireGuard Peer Management** (`WireGuardPeerService.cs`):
  - Unique `/32` IP allocation (`10.66.0.10+`), peer revocation, and audit logging without ever storing or exposing private keys.
