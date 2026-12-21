# DroidDesk — Phase 4.2.1 Final Three-Process Integration Audit

**Date**: 2026-12-20  
**Scope**: Source-code-level audit of three-process IPC (`Service`, `SessionAgent`, `Companion`), WTS session notifications, and test classification (no source code modified).

---

## 1. Three-Process IPC & Lifecycle Audit Matrix

| Requirement | Actual Source & Methods | Classification | Remaining Gaps |
| :--- | :--- | :--- | :--- |
| **Named Pipe Framing & ACLs** | `SecureNamedPipeIpc.cs` (`CreateRestrictedPipeSecurity`, `WriteFramedMessageAsync`, `ReadFramedMessageAsync`) | **PASS** | 4-byte framing, 16 KB limit, `PipeSecurity` ACLs, and real `NamedPipeServerStream` ↔ `NamedPipeClientStream` test exist. |
| **Service IPC Listener** | `AgentWorker.cs` | **FAIL (Not Wired)** | `SecureNamedPipeIpc.RunServerOnceAsync` is not yet hosted in a background loop inside `AgentWorker.cs`. |
| **SessionAgent IPC** | `RemoteDesktopPipeline.cs`, `SessionBroker.cs` | **FAIL (Not Wired)** | `SessionAgent` does not yet connect to `SecureNamedPipeIpc` as a client or host. |
| **Companion IPC** | `MainWindow.xaml.cs` (`RefreshStatusAsync`) | **PARTIAL** | Calls `SecureNamedPipeIpc.QueryStatusAsync()` on load, but does not yet bind the returned `IpcStatusSnapshot` to the WPF UI. |
| **WTS Notifications** | `WindowsSessionSupervisor.cs` (`OnSessionEvent`, `LaunchInUserSession`) | **PARTIAL** | `WTSQueryUserToken` + `CreateProcessAsUser` and `OnSessionEvent` exist, but `ServiceBase.OnSessionChange` / `WTSRegisterSessionNotification` is not yet wired to feed `OnSessionEvent`. |

---

## 2. Test Classification (29 `.NET` Tests)
- **Real In-Process Integration Tests (6)**: `Phase1EndToEndTests` (2), `Phase2SessionTests` (1), `HealthEndpointTests` (2), `Phase4WindowsAgentTests.SecureNamedPipeIpc_ServerAndClientRoundtripOverNamedPipe` (1).
- **Unit & Security Boundary Tests (23)**: `SecurityBoundaryTests` (8), `ContractTests` (2), `WindowsModuleTests` (2), `WindowsIdentityAndMonitorTests` (2), `Phase2MediaAndInputTests` (4), `Phase4WindowsAgentTests` (3).
- **Interactive Windows Session Tests (`LaunchInUserSession`)**: **NOT EXECUTED** (requires `LocalSystem` service context).
