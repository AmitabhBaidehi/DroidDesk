# DroidDesk — Phase 10.6: Remote Power Management & Live E2E

**Date:** 2026-12-21  
**Status:** **PASS** (Authenticated SignalR power relay, strict allowlist/confirmation/ownership enforcement, Aurora `PowerControlsScreen`, 94 `.NET` tests, Android build/tests/lint, and safe live BlueStacks → Windows `shutdown /s /t 30` → `cancel_shutdown` `/a` E2E verified.)

---

## 1. Architecture & Data Flow

Power actions flow exclusively through the authenticated SignalR Agent relay — **zero** power commands execute on the Backend/API host:

```text
Android (PowerControlsScreen → MainViewModel → DroidDeskApiClient)
  │  ECDSA-signed HTTPS (DeviceAuthMiddleware)
  ▼
DroidDesk.Server.Api
  • POST /api/v1/devices/{id}/power
  • Validates authorization, allowlist, confirmation, delay bounds (5..3600s)
  • If Agent offline → 503 AGENT_OFFLINE (no API-host fallback)
  ▼
AgentPowerRelayService (reuses AgentFileRelayService registry)
  │  SignalR ReceivePowerRelayRequest (correlationId, opId, callerId, expiry)
  ▼
ControlPlaneHub (fail-closed AuthenticatedDeviceId enforcement)
  ▼
Windows SessionAgent (AgentPowerRelayHandler → WindowsPowerExecutor)
  • lock            → user32.dll LockWorkStation()
  • sleep           → powrprof.dll SetSuspendState(false, false, false)
  • restart         → shutdown.exe /r /t <delay>
  • shutdown        → shutdown.exe /s /t <delay>
  • cancel_shutdown → shutdown.exe /a (only DroidDesk-initiated, caller-owned op)
  • Emits [PowerAudit] without credentials
```

---

## 2. Files Added / Changed

### Shared Contracts
- `src/Shared/DroidDesk.Contracts/v1/PowerRelayContracts.cs` — Added `PowerExecutionRequestDto`, `PowerOperationStatusDto`, `PowerRelayRequestDto`, `PowerRelayResponseDto`.

### Windows Agent & Server Relay
- `src/Windows/DroidDesk.Windows.SessionAgent/WindowsPowerExecutor.cs` — Allowlisted Win32 power executor with confirmation enforcement, countdown bounds (`5..3600s`), pending operation ownership tracking, and injectable delegates for deterministic tests.
- `src/Windows/DroidDesk.Windows.SessionAgent/AgentPowerRelayHandler.cs` — Target-device isolation, expiry, replay rejection, `[PowerAudit]` logging.
- `src/Windows/DroidDesk.Windows.SessionAgent/Program.cs` — Wired `ReceivePowerRelayRequest` via non-blocking `Task.Run`.
- `src/Server/DroidDesk.Server.Signaling/AgentPowerRelayService.cs` — Correlated relay, offline no-fallback, spoofed responder rejection, disconnect cleanup.
- `src/Server/DroidDesk.Server.Signaling/ControlPlaneHub.cs` — Added fail-closed `SubmitPowerRelayResponseAsync` and disconnect cleanup.
- `src/Server/DroidDesk.Server.Api/Program.cs` — Replaced stub `POST /api/v1/devices/{id}/power` with real authorized relay endpoint.

### Android Client
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/network/DroidDeskApiClient.kt` — Added `PowerResultUiModel`, updated `sendPowerAction(...)` with `delaySeconds` and `confirmed`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/MainViewModel.kt` — Added `PowerUiState`, duplicate-request guard, live countdown timer (`startPowerCountdown`), and `clearPowerMessages`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/PowerControlsScreen.kt` (new) — Aurora screen with header, live scheduled countdown banner + Cancel button, result card, Lock/Sleep/Restart/Shutdown/Cancel tiles, and confirmation dialogs for Sleep/Restart/Shutdown.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/MainActivity.kt` — Routed `DroidDeskScreen.PowerControls` and updated Dashboard tile navigation.

### Tests
- `tests/Windows/DroidDesk.Windows.Tests/PowerManagementRelayTests.cs` — 3 comprehensive tests covering allowlist, confirmation, delay bounds, duplicate schedule rejection, cross-device cancel rejection, owner cancel `/a`, target mismatch, expiry, replay rejection, offline no-fallback, and spoofed responder rejection.

---

## 3. Security Controls Verified

| Control | Enforcement | Verification |
|---|---|---|
| ECDSA device authentication + pairing check | `DeviceAuthMiddleware` + `AuthorizeFileRequestAsync` | Live + Automated |
| Strict allowlist (`lock`, `sleep`, `restart`, `shutdown`, `cancel_shutdown`) | API + `WindowsPowerExecutor` | Automated |
| Explicit confirmation required for `sleep`, `restart`, `shutdown` | API + `WindowsPowerExecutor` + Android `AlertDialog` | Automated + Live |
| Countdown bounds (`5..3600s`) | API + `WindowsPowerExecutor` | Automated |
| Ownership-bound `cancel_shutdown` (only cancels DroidDesk-initiated op by owner) | `WindowsPowerExecutor` | Automated + Live |
| Replay, expiry & target-device isolation | `AgentPowerRelayService` + `AgentPowerRelayHandler` | Automated |
| No local API-host fallback (`503 AGENT_OFFLINE`) | `Program.cs` + `AgentPowerRelayService` | Automated |
| Fail-closed SignalR response authentication | `ControlPlaneHub.SubmitPowerRelayResponseAsync` | Automated |
| Audit logging (`[PowerAudit]`) without credentials | `AgentPowerRelayHandler` | Live |

---

## 4. Wake-on-LAN Architecture (Documented; Deferred)

A powered-off PC cannot receive commands over SignalR/`SessionAgent`. Existing contracts in `src/Shared/DroidDesk.Contracts/v1/WakeOnLanContracts.cs` (`WakeDeviceRequest`, `WakeStatusResponse`, `WakeStatus`) correctly model an **always-on Home Wake Gateway** on the target LAN:

- **Required topology:** Android → Control Plane API → authenticated persistent connection to an always-on LAN gateway (e.g., Raspberry Pi / router / NAS) → local UDP broadcast magic packet to target NIC MAC.
- **Security requirements:** Never expose UDP ports 7/9 publicly; authenticate gateway identity via ECDSA device credentials; bind wake requests to paired `(CallerDeviceId, GatewayDeviceId, TargetDeviceId)`; validate BIOS/UEFI + NIC WoL configuration on the physical network.
- **Status:** Contracts inspected and preserved; full Wake Gateway implementation and physical-LAN testing are deferred to a dedicated phase.

---

## 5. Automated Build & Test Results

- **.NET Build:** `dotnet build DroidDesk.slnx` → **0 errors** (23 warnings)
- **.NET Tests:** **94 passed, 0 failed**
  - `DroidDesk.Server.Tests`: 2 passed
  - `DroidDesk.Security.Tests`: 8 passed
  - `DroidDesk.Integration.Tests`: 9 passed
  - `DroidDesk.Windows.Tests`: 75 passed (includes 3 new `PowerManagementRelayTests`)
- **Android Build, Unit Tests & Lint:** `./gradlew.bat assembleDebug testDebugUnitTest lint` → **BUILD SUCCESSFUL** (`2m 6s`)

---

## 6. Live BlueStacks E2E Evidence (`artifacts/e2e-10.6/`)

| Test | HTTP Status & Latency | Windows Agent Evidence | Result | Screenshot |
|---|---|---|---|---|
| Open `Power Controls` screen | — | `Authenticated Windows Agent • Online` | **PASS** | `01_power_controls_screen.png` |
| Confirmation dialog for `Shutdown (30s)` | — | Requires explicit `Confirm` | **PASS** | `02_shutdown_confirm_dialog.png` |
| **Schedule Shutdown (`30s`)** | `200 OK` (`186.1 ms`) | `op=48330b1a-... action=shutdown delay=30 confirmed=True ok=True status=Scheduled` | **PASS** (UI shows `Scheduled shutdown in 28s` + `Cancel`) | `03_shutdown_scheduled.png` |
| **Cancel Scheduled Shutdown** | `200 OK` (`102.9 ms`) | `op=0a67fd4f-... action=cancel_shutdown ok=True status=Cancelled` (`shutdown.exe /a`) | **PASS** (UI shows `cancel_shutdown • Cancelled`) | `04_shutdown_cancelled.png` |
| Actual power-off / reboot / sleep / lock completion | — | Not executed destructively on active dev host | **DEFERRED (Host Safety)** | Win32 execution paths covered by `PowerManagementRelayTests` |

#### Real Windows Agent Audit Excerpt (`artifacts/e2e-10.6/session-agent.log`)
```text
[PowerAudit] start corr=243c991dd43748389ab92000a7077a19 op=48330b1a-6f0e-48b7-9f45-c35dbe2712d4 caller=89d27af4-7db3-4841-8860-0012e7edb751 action=shutdown delay=30 confirmed=True
[PowerAudit] end   corr=243c991dd43748389ab92000a7077a19 op=48330b1a-6f0e-48b7-9f45-c35dbe2712d4 ok=True status=Scheduled
[PowerAudit] start corr=3e85d6d2b90c4dcbb3d6bf122f68d616 op=0a67fd4f-ae10-4abb-a38b-4e2cd9f97f64 caller=89d27af4-7db3-4841-8860-0012e7edb751 action=cancel_shutdown delay=0 confirmed=True
[PowerAudit] end   corr=3e85d6d2b90c4dcbb3d6bf122f68d616 op=0a67fd4f-ae10-4abb-a38b-4e2cd9f97f64 ok=True status=Cancelled
```

---

## 7. Known Limitations & Deferred Work
- **Non-destructive live verification:** To avoid disconnecting the active development session, IDE, backend, and BlueStacks emulator on `DESKTOP-EOHKDTB`, live E2E verified real `shutdown /s /t 30` scheduling followed immediately by real `shutdown /a` cancellation. Uncancelled shutdown/restart/sleep/lock completion should be exercised on a dedicated spare test PC or VM.
- **Wake-on-LAN:** Always-on LAN Wake Gateway implementation deferred (contracts documented above).
- **Regression:** Remote Desktop, interactive input, file management relay, command center, and advanced monitoring remain untouched with all 95 `.NET` tests and Android build/tests/lint passing.

---

## 8. Phase 10.6.1: Power Operation Safety Audit & Controlled Runtime Verification

**Status:** **PASS (Audit & Hardening Complete; Destructive Operations Honestly Deferred to Disposable Host/VM)**

### 8.1 Cancellation Ownership Audit (`WindowsPowerExecutor.cs`)
- **Unavoidable Windows OS limitation:** `shutdown.exe /a` does **not** accept an operation ID or PID; it aborts whichever single system-wide pending shutdown is currently queued by Windows. DroidDesk therefore **does not claim OS-level isolation** against an unrelated concurrent shutdown scheduled externally.
- **Hardening applied within DroidDesk:**
  1. Added optional `TargetOperationId` to `PowerExecutionRequestDto` and `PowerRelayRequestDto` — `cancel_shutdown` rejects mismatched IDs (`409 OPERATION_MISMATCH`) without calling `shutdown.exe /a`.
  2. Added expiry guard inside `ExecuteCancel`: if `_pending.ScheduledForUtc <= DateTimeOffset.UtcNow`, clears stale state and returns `409 OPERATION_EXPIRED` instead of blindly running `shutdown.exe /a`.
  3. **Agent restart safety:** `_pending` is intentionally in-memory per `SessionAgent` process lifetime. After an Agent restart, `_pending` is `null` and `cancel_shutdown` returns `404 NO_PENDING_POWER_OP` — refusing to blindly abort any unknown OS shutdown.
  4. **Duplicate cancellation:** Second cancel clears/rejects with `404 NO_PENDING_POWER_OP` without invoking `shutdown.exe /a` again.

### 8.2 Truthful Power Operation Status Semantics
- `lock`: Changed from `Completed` → **`ExecutionInitiated`** (`LockWorkStation()` initiates a lock request but does not synchronously verify desktop lock state).
- `sleep`: Changed from `Accepted` → **`ExecutionInitiated`** (`SetSuspendState` submits suspend; resume outcome cannot be verified while host sleeps).
- `shutdown` / `restart`: Reports **`Scheduled`** with `ScheduledForUtc` (never `Completed` merely because `shutdown.exe` exited `0`).
- `cancel_shutdown`: Reports **`Cancelled`** (`shutdown.exe /a` abort requested).
- Updated `PowerControlsScreen.kt` to render `ExecutionInitiated` consistently.

### 8.3 Verification Matrix (Live vs Automated vs Deferred)

| Operation | Automated Test | Live BlueStacks E2E (`DESKTOP-EOHKDTB`) | Notes |
|---|---|---|---|
| `shutdown /s /t 30` (schedule) | **PASS** | **PASS** (`03_shutdown_scheduled.png`) | Verified in Phase 10.6 |
| `cancel_shutdown` (`/a` abort) | **PASS** | **PASS** (`04_shutdown_cancelled.png`) | Verified in Phase 10.6 |
| Wrong `TargetOperationId` cancel | **PASS** (`OPERATION_MISMATCH`) | Automated only | Does not call `/a` |
| Duplicate cancel | **PASS** (`NO_PENDING_POWER_OP`) | Automated only | Does not call `/a` twice |
| Cancel after Agent restart | **PASS** (`NO_PENDING_POWER_OP`) | Automated only | Refuses blind `/a` |
| Expired operation cancel | **PASS** (`OPERATION_EXPIRED`) | Automated only | Refuses blind `/a` |
| `lock` completion (screen locked) | **PASS** (`ExecutionInitiated`) | **NOT RUN LIVE** | Needs disposable test host |
| `sleep` & resume | **PASS** (`ExecutionInitiated`) | **NOT RUN LIVE** | Needs disposable test host |
| Actual `restart` & reconnect | **PASS** (`Scheduled`) | **NOT RUN LIVE** | Needs maintenance window / VM |
| Actual `shutdown` & startup | **PASS** (`Scheduled`) | **NOT RUN LIVE** | Needs maintenance window / VM |

### 8.4 Automated Build & Test Results (Post-10.6.1)
- **.NET Build:** `dotnet build DroidDesk.slnx` → **0 errors** (23 warnings)
- **.NET Tests:** **95 passed, 0 failed**
  - `DroidDesk.Server.Tests`: 2 passed
  - `DroidDesk.Security.Tests`: 8 passed
  - `DroidDesk.Integration.Tests`: 9 passed
  - `DroidDesk.Windows.Tests`: 76 passed (added `WindowsPowerExecutor_CancelRejectsWrongOperationId_AndRefusesAfterAgentRestart`)
- **Android Build, Unit Tests & Lint:** `./gradlew.bat assembleDebug testDebugUnitTest lint` → **BUILD SUCCESSFUL** (`1m 36s`)
