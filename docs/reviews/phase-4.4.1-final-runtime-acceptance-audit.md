# DroidDesk — Phase 4.4.1 Final WTS and Bidirectional IPC Runtime Audit

**Date**: 2026-12-20  
**Scope**: Read-only source-code audit of `DroidDeskServiceLifetime.cs`, `Program.cs`, `AgentWorker.cs`, `WindowsSessionSupervisor.cs`, `SecureNamedPipeIpc.cs`, and `SessionBroker.cs`. No source code was modified.

---

## 1. Runtime Acceptance Matrix

| Requirement | Source Files & Methods | Classification | Findings & Remaining Gaps |
| :--- | :--- | :--- | :--- |
| **WTS Service Lifetime** | `DroidDeskServiceLifetime.cs`, `Program.cs` | **PASS** | `IHostLifetime` registered with `CanHandleSessionChangeEvent = true`; `OnSessionChange` forwards `Logon`/`Logoff`/`Lock`/`Unlock`/`ConsoleConnect`/`ConsoleDisconnect` to `WindowsSessionSupervisor.OnSessionEvent`. |
| **SessionAgent Launch on WTS** | `WindowsSessionSupervisor.cs` (`OnSessionEvent`, `LaunchInUserSession`) | **PARTIAL** | `OnSessionEvent` updates `_activeSessionId` and `_isSessionLocked`, but does not yet automatically invoke `LaunchInUserSession` on `Logon`. |
| **Bidirectional IPC** | `AgentWorker.RunIpcListenerAsync`, `SecureNamedPipeIpc.RunBidirectionalServerOnceAsync` | **PARTIAL** | `RunBidirectionalServerOnceAsync` & `SendAgentHeartbeatAsync` are implemented and tested, but `AgentWorker.RunIpcListenerAsync` still calls `RunServerOnceAsync` (`IpcStatusSnapshot`) rather than `RunBidirectionalServerOnceAsync`. |
| **Periodic Heartbeat Scheduling** | `SessionBroker.cs` (`SendAgentHeartbeatAsync`) | **FAIL (Not Scheduled)** | `SendAgentHeartbeatAsync` is implemented, but no background timer in `SessionAgent` invokes it periodically. |

---

## 2. Test Classification (31 `.NET` Tests)
- **Real In-Process Integration Tests (8)**: `Phase1EndToEndTests` (2), `Phase2SessionTests` (1), `HealthEndpointTests` (2), `Phase4WindowsAgentTests` IPC tests (3).
- **Unit & Security Boundary Tests (23)**: `SecurityBoundaryTests` (8), `ContractTests` (2), `WindowsModuleTests` (2), `WindowsIdentityAndMonitorTests` (2), `Phase2MediaAndInputTests` (4), `Phase4WindowsAgentTests` unit tests (5).
- **Live `LocalSystem` Windows Service `OnSessionChange` Tests**: **NOT EXECUTED**.
