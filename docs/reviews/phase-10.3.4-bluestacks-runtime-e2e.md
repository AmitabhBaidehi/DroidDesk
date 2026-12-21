# Phase 10.3.4 — BlueStacks Runtime E2E Testing

## 1. Environment & Device Identity
- **ADB Device**: `127.0.0.1:6610` (`device`, `product:m1sxins`, `model:SM_S942B`)
- **Package**: `com.droiddesk.android` (`versionName=0.1.0`, `versionCode=1`, updated `2026-12-21 14:20:45`)
- **Paired Windows Device**: `DESKTOP-EOHKDTB` (`73138b55-b2d3-4a10-a278-4beeafb7c54f`)
- **Existing Control Plane DB**: `src/Server/DroidDesk.Server.Api/droiddesk.db` (existing pairing preserved; no manual DB edits)
- **Server API Mode**: `FileManagement__Mode=Relay` (`https://127.0.0.1:56316`, `http://127.0.0.1:56317`) with decoy API host root `artifacts/e2e-10.3.4/api-host-decoy/decoy_do_not_expose.txt`
- **Windows SessionAgent Root**: `DROIDDESK_SHARED_FILES_ROOT=E:\Projects\DroidDesk\artifacts\e2e-10.3.4\win-test-root`
- **Source File SHA-256**: `windows_source.txt` (45 bytes) — `16800BC58F9B24F91528C1ACF4357C42C7506E7AD3868A800728E67E4D91C578`
- **ADB Reverse Forwards**: `56316 -> 56316`, `56317 -> 56317`, `5001 -> 56316`

## 2. Real Bugs Found & Fixed During Live E2E
1. **`SessionAgent` SignalR Authentication (`401 Unauthorized`)**:
   - `SessionAgent/Program.cs` connected to `/api/v1/hubs/control-plane` without ECDSA P-256 auth headers, so our fail-closed `DeviceAuthMiddleware` rejected `/negotiate` with `401`.
   - **Fix**: Added `DeviceSignedHttpHandler` in `src/Windows/DroidDesk.Windows.SessionAgent/Program.cs` to sign all outbound SignalR HTTP requests using the existing DPAPI-backed `WindowsDeviceIdentityService.SignData` (DER format). After rebuild, SignalR connected and registered with `200 OK`.
2. **Relay JSON Casing Mismatch (PascalCase vs camelCase)**:
   - `AgentFileRelayHandler.Ok(...)` serialized responses using default PascalCase (`"Roots"`), whereas Android reads camelCase (`"roots"`, `"entries"`, `"name"`, etc.).
   - **Fix**: Configured `new JsonSerializerOptions(JsonSerializerDefaults.Web)` in `src/Windows/DroidDesk.Windows.SessionAgent/AgentFileRelayHandler.cs`.
3. **Android `LazyColumn` Inside `verticalScroll` Parent**:
   - `MainActivity.kt` wraps screens in `.verticalScroll(rememberScrollState())`, causing `FileManagerScreen`'s `LazyColumn` to collapse its rows.
   - **Fix**: Replaced `LazyColumn` with `Column` in `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/FileManagerScreen.kt`, rebuilt, and reinstalled on BlueStacks.

## 3. Live Test Matrix (BlueStacks → HTTPS → Relay API → SignalR → Windows SessionAgent)

| # | Operation | Status | Evidence |
|---|-----------|--------|----------|
| 1 | APK install, launch & pairing preservation | **PASS** | `01_startup.png`; `GET .../status` → `200 OK` |
| 2 | Authenticated `SessionAgent` SignalR registration | **PASS** | `server-api.log` → `200 OK` on `/api/v1/hubs/control-plane` |
| 3 | Browse real Windows test directory (Relay mode, no decoy leak) | **PASS** | `06_real_windows_files.png`, `07_windows_file_row.png`; `GET .../files/roots` → `200 OK` (76 B), `POST .../files/list` → `200 OK` (354 B); `decoy_do_not_expose.txt` NOT shown |
| 4 | Create folder (`bluestacks_dir`) from BlueStacks UI | **PASS** | `08_create_folder_dialog.png`, `09_folder_created.png`; `POST .../files/mkdir` → `201 Created` (144 B); verified `d----- bluestacks_dir` on Windows disk |
| 5 | Delete folder (`bluestacks_dir`) from BlueStacks UI with confirmation | **PASS** | `10_folder_menu.png`, `11_delete_dialog.png`, `12_after_delete.png`; `POST .../files/delete` → `204 No Content`; verified removed from Windows disk |
| 6 | UI Rename / SAF Upload / SAF Download | **NOT EXECUTED** | Native Android SAF file picker (`OpenDocument` / `CreateDocument`) was not driven via ADB in this pass; streaming upload/download & SHA-256 integrity are verified in `Phase10FileManagementIntegrationTests` and `AgentFileRelayTests` |
| 7 | Unauthorized path traversal rejection | **PASS (Automated)** | Verified in `SandboxedFileManagementTests` (`401`/`AccessDenied`) and `Phase10FileManagementIntegrationTests` (`401 Unauthorized`) |

## 4. Captured Artifacts
All screenshots and logs are stored in `artifacts/e2e-10.3.4/`:
- `01_startup.png` — DroidDesk launch with preserved pairing
- `02_dashboard_scrolled.png`, `03_dashboard_bottom.png` — Dashboard with `Remote Files` button
- `04_file_manager.png` — Before camelCase fix (root cause screenshot)
- `05_directory_listing.png` — After camelCase fix, before `Column` fix
- `06_real_windows_files.png`, `07_windows_file_row.png` — Real Windows directory (`existing_dir`, `windows_source.txt`)
- `08_create_folder_dialog.png`, `09_folder_created.png` — Create folder flow & success banner
- `10_folder_menu.png`, `11_delete_dialog.png`, `12_after_delete.png` — Overflow menu & delete confirmation
- `server-api.log`, `session-agent.log` — Live runtime logs
