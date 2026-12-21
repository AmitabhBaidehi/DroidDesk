# DroidDesk — Phase 10.5: Advanced System Monitoring, Telemetry & Live E2E Verification

**Date:** 2026-12-21  
**Status:** **PASS** (Genuine Windows Agent telemetry verified live on BlueStacks ↔ `DESKTOP-EOHKDTB`, cross-checked against PowerShell reference measurements, SQLite history chart verified, offline `503` / recovery `200` verified, all 88 `.NET` tests and Android build/tests/lint green.)

---

## 1. Existing Architecture Findings

Prior to Phase 10.5:
- `SystemMonitorService.cs` was a Phase 0 stub returning `CpuUsagePercent = 0.0` and .NET GC memory estimates instead of OS RAM.
- Disk monitoring lacked volume labels, filesystems, used bytes, and usage percentages.
- Network adapters, throughput deltas, process CPU%, uptime, boot time, OS build, and CPU info were missing.
- No historical telemetry table existed in SQLite (only single-row `DeviceHeartbeats`).
- Android `DeviceDashboardScreen` and `DeviceDetailsScreen` only read static heartbeat snapshots without live Agent telemetry, history charts, disk partitions, network adapters, or process lists.

---

## 2. Telemetry Architecture & Data Flow

All telemetry executes directly on the target Windows PC through the authenticated SignalR Agent relay — **zero** API-host fallback:

```text
Android (DeviceDashboardScreen / DeviceDetailsScreen → MainViewModel → DroidDeskApiClient)
  │  ECDSA-signed HTTPS (DeviceAuthMiddleware)
  ▼
DroidDesk.Server.Api
  • GET /api/v1/devices/{id}/telemetry?sort=memory|cpu&maxProcesses=20
  • GET /api/v1/devices/{id}/telemetry/history?range=15m|1h|24h
  • If Agent offline → 503 AGENT_OFFLINE (no API-host fallback)
  ▼
AgentTelemetryRelayService (reuses AgentFileRelayService registry)
  │  SignalR ReceiveTelemetryRelayRequest (correlationId, expiry, targetDeviceId)
  ▼
ControlPlaneHub (fail-closed AuthenticatedDeviceId enforcement)
  ▼
Windows SessionAgent (AgentTelemetryRelayHandler, non-blocking Task.Run)
  ▼
WindowsTelemetryCollector (Win32 GetSystemTimes, GlobalMemoryStatusEx,
                           DriveInfo, NetworkInterface deltas, safe Process enum)
  ▼
Snapshot → SQLite TelemetryHistory (schema v3, 24h retention, throttled >= 3s) → Android UI
```

---

## 3. Files Added / Changed

### Shared Contracts
- `src/Shared/DroidDesk.Contracts/v1/TelemetryContracts.cs` — Added `TelemetrySnapshotDto`, `CpuTelemetryDto`, `MemoryTelemetryDto`, `DiskTelemetryDto`, `NetworkTelemetryDto`, `NetworkAdapterTelemetryDto`, `ProcessTelemetryDto`, `SystemInfoTelemetryDto`, `TelemetryHistoryPointDto`, `TelemetryHistoryResponseDto`, `TelemetryRelayRequestDto`, `TelemetryRelayResponseDto`.

### Windows Telemetry Collector & Agent
- `src/Windows/DroidDesk.Windows.Monitoring/WindowsTelemetryCollector.cs` — Real Win32 `GetSystemTimes` CPU delta, `GlobalMemoryStatusEx` RAM/pagefile/pressure, all ready fixed `DriveInfo` volumes (capacity only), `NetworkInterface` counter-delta throughput (reset-safe, non-negative), bounded safe `Process` listing (no command-line arguments, `--` when `TotalProcessorTime` is denied), registry CPU name/MHz, `TickCount64` uptime, and `>= 900 ms` snapshot cache gate.
- `src/Windows/DroidDesk.Windows.Monitoring/SystemMonitorService.cs` — Delegates to `WindowsTelemetryCollector` (no duplicate implementation).
- `src/Windows/DroidDesk.Windows.SessionAgent/AgentTelemetryRelayHandler.cs` — Target-device isolation, expiry, replay protection.
- `src/Windows/DroidDesk.Windows.SessionAgent/Program.cs` & `DroidDesk.Windows.SessionAgent.csproj` — Referenced `DroidDesk.Windows.Monitoring` and wired `ReceiveTelemetryRelayRequest` via non-blocking `Task.Run`.

### Server Relay, API & SQLite History
- `src/Server/DroidDesk.Server.Signaling/AgentTelemetryRelayService.cs` — Correlated relay, offline no-fallback, spoofed responder rejection, disconnect cancellation.
- `src/Server/DroidDesk.Server.Signaling/ControlPlaneHub.cs` — Added fail-closed `SubmitTelemetryRelayResponseAsync` and disconnect cleanup.
- `src/Server/DroidDesk.Server.Api/Data/SqliteDbFactory.cs` — Migration **v3** adding `TelemetryHistory` table + index `(DeviceId, CapturedAtUtc)`.
- `src/Server/DroidDesk.Server.Api/Services/TelemetryHistoryRepository.cs` — Throttled writes (`>= 3s`), 24h retention cleanup, bucketed `15m` / `1h` / `24h` queries.
- `src/Server/DroidDesk.Server.Api/Program.cs` — Registered services, added `GET /telemetry` & `GET /telemetry/history`, and updated `GET /status` to reflect live SignalR connectivity.

### Android Client
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/network/DroidDeskApiClient.kt` — Added typed telemetry models, `getLiveTelemetry(...)`, `getTelemetryHistory(...)`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/MainViewModel.kt` — Added `TelemetryUiState`, `refreshLiveTelemetry(force)`, `loadTelemetryHistory(range)`, `setTelemetryProcessSort(sort)` with overlapping-request guard.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/TelemetryWidgets.kt` — Aurora-styled `TelemetryHistoryChartCard` (Canvas sparkline + `15m`/`1h`/`24h` chips), `DiskPartitionsCard`, `NetworkAdaptersCard`, `TopProcessesCard` (RAM/CPU sort chips), `TelemetryStatusBanner`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/MainActivity.kt` — Wired live telemetry into `DeviceDashboardScreen` and full breakdown into `DeviceDetailsScreen` (never shows fake `0%` when offline/missing).

### Tests
- `tests/Windows/DroidDesk.Windows.Tests/TelemetryMonitoringTests.cs` — 4 tests covering real collection + concurrency, counter resets & short intervals, target isolation/expiry/replay, offline no-fallback & spoofed responder rejection.
- `tests/Integration/DroidDesk.Integration.Tests/Phase5SecurityAndPersistenceTests.cs` — Updated schema migration assertion to version `3`.

---

## 4. Automated Build & Test Results

- **.NET Build:** `dotnet build DroidDesk.slnx` → **0 errors** (15 warnings)
- **.NET Tests:** **88 passed, 0 failed**
  - `DroidDesk.Server.Tests`: 2 passed
  - `DroidDesk.Security.Tests`: 8 passed
  - `DroidDesk.Integration.Tests`: 9 passed
  - `DroidDesk.Windows.Tests`: 69 passed (includes 4 new `TelemetryMonitoringTests`)
- **Android Build, Unit Tests & Lint:** `./gradlew.bat assembleDebug testDebugUnitTest lint` → **BUILD SUCCESSFUL** (`1m 46s`)

---

## 5. Live BlueStacks E2E Verification (`127.0.0.1:6610` ↔ `DESKTOP-EOHKDTB`)

### Windows PowerShell Reference vs Android Live Telemetry

| Metric | Windows PowerShell Reference | Android Live Display | Match |
|---|---|---|---|
| **Agent Status** | `SessionAgent` connected | `● Online` | **PASS** |
| **CPU Utilization** | `13%` avg (`Win32_Processor`) | `13.8%` (after refresh; `30.6%` initial) | **PASS** |
| **Physical RAM** | `75%` (`15.87 GB` total) | `75.8%` → `76.5%` | **PASS** |
| **Disk `C:` (NTFS)** | `68.9%` (`319.9 / 464.1 GB`) | `68.9%` (`319.9 GB / 464.1 GB`) | **EXACT** |
| **Disk `E:` (Study)** | `44.4%` | `44.4%` | **EXACT** |
| **Disk `F:` (Games)** | `63.4%` | `63.4%` | **EXACT** |
| **Disk `H:` (Backup)** | `58.5%` | `58.5%` | **EXACT** |
| **Disk `I:` (Local Disk)** | `52.7%` | `52.7%` | **EXACT** |
| **Disk `J:` (SONGS & VIDEOS)** | `83.4%` | `83.4%` | **EXACT** |
| **Disk `K:` (PHOTOS)** | `69.0%` | `69.0%` | **EXACT** |
| **Disk `L:` (Local Disk)** | `44.5%` | `44.5%` | **EXACT** |
| **Disk `N:` (GAMES & PROGRAMS)** | `59.5%` | `59.5%` | **EXACT** |
| **Network Throughput** | Active traffic | `↓ 17.3 KB/s  ↑ 438.1 KB/s` | **PASS** |
| **System Uptime** | Boot delta | `Uptime 3h 27m` | **PASS** |
| **Top Process #1** | `HD-Player (17360) 2420.2 MB` | `HD-Player (17360) 4.4% 2.4 GB` | **PASS** |
| **Top Process #2** | `chrome (18452) 556.1 MB` | `chrome (18452) 0.0% 553.5 MB` | **PASS** |
| **Top Process #3** | `explorer (9652) 383.2 MB` | `explorer (9652) 0.0% 384.1 MB` | **PASS** |
| **Protected Processes** | `sqlservr`, `MsMpEng` | `-- 378.8 MB`, `-- 373.6 MB` (no fake `0.0%`) | **PASS** |

### Offline & Recovery Test Evidence
- Live telemetry online: `GET /api/v1/devices/.../telemetry?sort=memory&maxProcesses=20` → **`200 OK`** (`235.9–516.3 ms`)
- History query: `GET /api/v1/devices/.../telemetry/history?range=15m` → **`200 OK`** (`69.3 ms`), chart rendered **3 buckets**
- Agent stopped: `GET /telemetry` → **`503 Service Unavailable`** (`20.8–52.9 ms`), UI displayed **`● Offline`** pill + **`Agent offline — live telemetry unavailable.`** + **`Retry`** (zero API-host fallback, zero fake `0%`)
- Agent restarted & Retry tapped: `GET /telemetry` → **`200 OK`** (`325.7 ms`), UI returned to **`● Online`**

### Captured Screenshots (`artifacts/e2e-10.5/`)
- `01_dashboard_live_telemetry.png` — Live Dashboard hero (`● Online`), CPU/RAM/Disk C:
- `02_dashboard_metrics_scroll.png` — CPU `13.8%`, Memory `76.5%`, Disk `68.9%`, Network `↓ 17.3 KB/s ↑ 438.1 KB/s`, `Uptime 3h 27m`
- `03_details_system_info.png` — `Agent 0.1.0 • Healthy`, History sparkline chart (`15m | 1h | 24h`, `3 buckets`), Disk `C:`
- `04_details_chart_disks.png` — All fixed NTFS partitions (`E:` through `N:`) matching PowerShell
- `05_details_net_procs.png` — Top Processes list (`RAM`/`CPU` chips)
- `06_dashboard_agent_offline.png` — Accurate `● Offline` state + retry banner (`503`)
- `07_dashboard_recovered.png` — Recovered live telemetry after Agent restart (`200`)

---

## 6. Known Limitations & Deferred Items
- Per-core CPU utilization and disk read/write MB/s throughput counters are deferred (Windows overall CPU via `GetSystemTimes` and disk capacity utilization are implemented and verified).
- Android auto-refresh triggers on screen entry and manual `Refresh`/`Retry`; background periodic polling timer can be added as a lightweight enhancement.
- Network adapter card was verified in telemetry JSON and UI rendering code; scrolling between `04_details_chart_disks.png` and `05_details_net_procs.png` skipped past it in the screenshot batch.

---

## 7. Phase 10.5.1: Monitoring Completion & Runtime Verification

**Status:** **PASS** (Per-core CPU via `NtQuerySystemInformation`, lifecycle-aware 5s automatic Android refresh, and honest unavailable-state handling for disk I/O counters verified live on BlueStacks ↔ `DESKTOP-EOHKDTB`.)

### 7.1 Implementation Details
1. **Per-Core CPU Monitoring (`src/Windows/DroidDesk.Windows.Monitoring/WindowsTelemetryCollector.cs`):**
   - Uses Win32 `ntdll.dll` `NtQuerySystemInformation(SystemProcessorPerformanceInformation = 8)`.
   - Computes exact per-logical-core utilization via `(IdleTime, KernelTime, UserTime)` deltas (`KernelTime` includes `IdleTime`).
   - Returns `null` on first baseline, counter reset, or zero total delta (never fabricates `0%`).
2. **Disk Read/Write Throughput (`src/Shared/DroidDesk.Contracts/v1/TelemetryContracts.cs`, `WindowsTelemetryCollector.cs`):**
   - Added nullable `ReadBytesPerSec`, `WriteBytesPerSec`, `ReadOpsPerSec`, `WriteOpsPerSec` to `DiskTelemetryDto`.
   - Uses `CreateFileW` (`\\.\X:`, zero access) + `DeviceIoControl(IOCTL_DISK_PERFORMANCE)` with safe delta/reset handling (`ComputeCounterRateBytesPerSec`, `ComputeOpsRatePerSec`).
   - Clearly separated from **Disk Capacity** (`UsagePercent`) in the UI; displays `Activity: Unavailable (collecting baseline)` when counters are unavailable or denied rather than fabricating `0`.
3. **Lifecycle-Aware Automatic Android Refresh (`MainViewModel.kt`, `MainActivity.kt`):**
   - Added configurable `autoRefreshIntervalMs = 5_000L`, `lastSuccessUtc`, `isPollingActive`, `startTelemetryPolling()`, and `stopTelemetryPolling()`.
   - Bound to `LocalLifecycleOwner` (`ON_RESUME` starts single polling loop; `ON_PAUSE` / `onDispose` cancels it).
   - Non-overlapping requests enforced (`if (!force && state.telemetry.isLoading) return`).
4. **DeviceDetailsScreen Integration (`TelemetryWidgets.kt`, `MainActivity.kt`):**
   - Added `PerCoreCpuCard` (2-column grid of logical cores with `%` and slim Aurora bar).
   - Updated `DiskPartitionsCard` to label `Capacity:` vs `Activity:` distinctly.

### 7.2 Automated Build & Test Results (Post-10.5.1)
- **.NET Build:** `dotnet build DroidDesk.slnx` → **0 errors** (15 pre-existing warnings)
- **.NET Tests:** **90 passed, 0 failed**
  - `DroidDesk.Server.Tests`: 2 passed
  - `DroidDesk.Security.Tests`: 8 passed
  - `DroidDesk.Integration.Tests`: 9 passed
  - `DroidDesk.Windows.Tests`: 71 passed (added `PerCoreCpu_And_DiskOpsRate_HandleDeltas_Resets_AndMissingIntervals` and `WindowsTelemetryCollector_SecondSamplePopulatesPerCoreCpu`)
- **Android Build, Unit Tests & Lint:** `./gradlew.bat assembleDebug testDebugUnitTest lint` → **BUILD SUCCESSFUL** (`1m 54s`)

### 7.3 Live BlueStacks Runtime Evidence (`artifacts/e2e-10.5.1/`)

| Check | Evidence | Result |
|---|---|---|
| **Automatic 5s refresh (no manual tap)** | 5 consecutive `GET /telemetry` `200 OK` polls (`432 ms`, `94 ms`, `84 ms`, `82 ms`, `101 ms`) automatically accumulated **12 buckets** in the History chart and updated `Last Telemetry: 2026-12-21 11:55:46 UTC` | **PASS** |
| **Per-Core CPU (Intel i3-10105F, 8 logical cores)** | `Core 0: 24.1%`, `Core 1: 14.7%`, `Core 2: 25.6%`, `Core 3: 17.2%`, `Core 4: 25.6%`, `Core 5: 19.7%`, `Core 6: 21.2%`, `Core 7: 21.6%` (`artifacts/e2e-10.5.1/03_per_core_cpu_live.png`) | **PASS** |
| **Disk Capacity vs Activity** | All 10 NTFS partitions rendered exact capacity `%` alongside `Activity: Unavailable (collecting baseline)` — **never fabricated `0`** (`artifacts/e2e-10.5.1/01_details_per_core_cpu.png`, `02_details_disk_io.png`) | **PASS (honest fallback)** |
| **History sparkline accumulation** | Chart grew from `3 buckets` (Phase 10.5) to **`12 buckets`** live (`03_per_core_cpu_live.png`) | **PASS** |

### 7.4 Remaining Limitations (Documented Honestly)
- **Disk I/O throughput on non-elevated volume handles:** On this Windows 11 host (`DESKTOP-EOHKDTB`), non-elevated `CreateFileW("\\.\C:", 0)` + `IOCTL_DISK_PERFORMANCE` did not yield live byte/op counters (likely requires elevated `Session 0` service privileges or PDH `\\LogicalDisk(*)\\Disk Read Bytes/sec` counter access). Per acceptance criteria, missing counters are surfaced as **Unavailable** rather than inventing zero values.
- **Follow-up:** Switch disk I/O sampling to Windows PDH (`pdh.dll` / `PerformanceCounter`) when running non-elevated in a future enhancement.

---

## 8. Phase 10.5.2: Reliable Non-Elevated Disk I/O Monitoring (PDH)

**Status:** **PASS** (Resolved the non-elevated disk I/O limitation completely using native Windows `pdh.dll` English `LogicalDisk` counters. Live read/write MB/s and IOPS verified on BlueStacks ↔ `DESKTOP-EOHKDTB` without administrator elevation.)

### 8.1 Implementation Details
- Added **`src/Windows/DroidDesk.Windows.Monitoring/PdhDiskIoMonitor.cs`**:
  - Uses native `pdh.dll` (`PdhOpenQueryW`, `PdhAddEnglishCounterW`, `PdhCollectQueryData`, `PdhGetFormattedCounterArrayW`, `PdhCloseQuery`).
  - Queries locale-independent English counters:
    - `\LogicalDisk(*)\Disk Read Bytes/sec`
    - `\LogicalDisk(*)\Disk Write Bytes/sec`
    - `\LogicalDisk(*)\Disk Reads/sec`
    - `\LogicalDisk(*)\Disk Writes/sec`
  - Maps directly by drive letter (`C:`, `D:`, `E:`, ...) without fragile physical-disk index guessing.
  - Explicitly excludes `_Total` and `HarddiskVolume*` instances.
  - Validates `PDH_FMT_COUNTERVALUE.CStatus` (`VALID_DATA` / `NEW_DATA`) and finite non-negative values; returns `null` on missing/invalid counters or first baseline sample (never fabricates zero).
  - Implements `IDisposable` to close native PDH query handles cleanly.
- Updated **`src/Windows/DroidDesk.Windows.Monitoring/WindowsTelemetryCollector.cs`**:
  - Replaced `IOCTL_DISK_PERFORMANCE` with `_pdhDiskIo.Sample()` and implemented `IDisposable`.
  - Preserved per-core CPU (`NtQuerySystemInformation`), memory (`GlobalMemoryStatusEx`), disk capacity, network deltas, processes, and Android lifecycle auto-refresh.
- Added **`PdhDiskIoMonitor_CollectsNonElevatedLogicalDiskCounters_AndDisposesCleanly`** in `tests/Windows/DroidDesk.Windows.Tests/TelemetryMonitoringTests.cs`.

### 8.2 Automated Verification (Post-10.5.2)
- **.NET Build:** `dotnet build DroidDesk.slnx` → **0 errors** (16 warnings)
- **.NET Tests:** **91 passed, 0 failed**
  - `DroidDesk.Server.Tests`: 2 passed
  - `DroidDesk.Security.Tests`: 8 passed
  - `DroidDesk.Integration.Tests`: 9 passed
  - `DroidDesk.Windows.Tests`: 72 passed (includes live non-elevated `PdhDiskIoMonitor` test)
- **Android:** No Android source changes required (existing `DiskPartitionsCard` already renders `R/W` MB/s + `IOPS` when non-null); Phase 10.5.1 `assembleDebug testDebugUnitTest lint` green.

### 8.3 Live BlueStacks E2E Evidence (`artifacts/e2e-10.5.2/`)
- **Execution context:** Normal **non-elevated** `SessionAgent` process on `DESKTOP-EOHKDTB`.
- **Real disk activity generated:** 3× write + read of a temporary `32 MB` file (`E:\Projects\DroidDesk\artifacts\e2e-10.5.2\pdh-probe.bin`, deleted immediately after).
- **Live Android Display (`01_disk_io_live_pdh.png`):**
  - `C: (Local Disk • NTFS)` — `68.9%` capacity | **`Activity: R 14.71 MB/s • W 401.8 KB/s • 1836/9 IOPS`**
  - `E: (Study • NTFS)` — `44.4%` capacity | **`Activity: R 12.8 KB/s • W 12.83 MB/s • 0/35 IOPS`**
  - `D:`, `F:`, `H:` — `Activity: R 0 B/s • W 0 B/s • 0/0 IOPS` (genuine idle counters)
- **Idle settlement:** `02_disk_io_idle_settled.png` captured 7s after probe cleanup.
- **No remaining blockers** for Phase 10.5. All acceptance criteria (per-core CPU, real non-elevated disk I/O throughput, disk capacity, RAM, network throughput, processes, history chart, lifecycle-aware 5s auto-refresh, offline `503` / recovery `200`) are verified live.
