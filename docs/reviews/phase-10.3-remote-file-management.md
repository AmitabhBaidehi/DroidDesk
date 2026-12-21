# Phase 10.3: Secure Remote File Management

## 1. Architecture & Data Flow
Remote file management operates completely independently of the WebRTC video/input pipeline over authenticated HTTPS REST endpoints:

```
Android FileManagerScreen (Aurora UI + OpenDocument/CreateDocument)
  → MainViewModel (FileManagerUiState + coroutine transfer jobs)
  → DroidDeskApiClient (ECDSA P-256 signed requests + streaming chunked I/O)
  → DeviceAuthMiddleware (signature, timestamp skew, nonce replay, O(1) SHA-256 streaming hash)
  → Control Plane API (/api/v1/devices/{id}/files/*) + AuthorizeFileRequestAsync
  → SandboxedFileService (root alias allowlist, canonical path + reparse-point checks, atomic temp-file upload)
```

## 2. Files & Methods Changed

### Shared & Windows
- `src/Shared/DroidDesk.Contracts/v1/FileContracts.cs`:
  - Added `RelativePath` on `FileEntryDto`.
  - Added `FileRootsResponse`, `CreateDirectoryRequest`, `RenameFileRequest`, `DeleteFileRequest`, and `FileTransferResultDto`.
- `src/Windows/DroidDesk.Windows.Contracts/IWindowsCapabilities.cs`:
  - Extended `ISandboxedFileService` with `GetRootAliases()`, `MaxUploadBytes`, `ChunkSizeBytes`, `GetMetadataAsync`, `CreateDirectoryAsync`, `RenameAsync`, `UploadStreamAsync`, and `DeleteAsync`.
- `src/Windows/DroidDesk.Windows.Files/SandboxedFileService.cs`:
  - Hardened `ResolveSafePath` against `..`, encoded traversal (`%2e`, `%2f`, `%5c`), absolute paths, null bytes, ADS (`:`), trailing dots/spaces, reserved Windows device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`-`COM9`, `LPT1`-`LPT9`), and symlink/junction/reparse-point escapes on every path segment.
  - Implemented `ListDirectoryAsync` (folders first, sorted, hides `.droiddesk-tmp-*` and reparse points), `GetMetadataAsync`, `CreateDirectoryAsync`, `RenameAsync`, `DeleteAsync` (blocks root deletion/rename), `OpenReadAsync` (async buffered stream), and `UploadStreamAsync` (chunked streaming, max-size check, `.droiddesk-tmp-*` staging, SHA-256 verification, atomic `File.Move`, temp cleanup on failure/cancellation).

### Control Plane API
- `src/Server/DroidDesk.Server.Api/DroidDesk.Server.Api.csproj`:
  - Added project references to `DroidDesk.Windows.Contracts` and `DroidDesk.Windows.Files` to reuse `SandboxedFileService` without duplication.
- `src/Server/DroidDesk.Server.Api/Middleware/DeviceAuthMiddleware.cs`:
  - Updated body hashing to stream through `SHA256.HashDataAsync` with `EnableBuffering(bufferThreshold: 64 * 1024)` instead of buffering entire uploads into a `MemoryStream`.
- `src/Server/DroidDesk.Server.Api/Program.cs`:
  - Registered `ISandboxedFileService` from `FileManagement:RootAliases` (defaulting to app-local `SharedFiles`, never system directories).
  - Added `AuthorizeFileRequestAsync` verifying paired/non-revoked caller and target device plus session ownership/target match when `sessionId` is supplied.
  - Implemented real endpoints under `/api/v1/devices/{id:guid}/files`: `GET /roots`, `POST /list`, `POST /metadata`, `POST /mkdir`, `POST /rename`, `POST /delete`, `POST /upload`, and `POST /download`.
  - Mapped `FileNotFoundException`/`DirectoryNotFoundException` to `404` and `InvalidDataException` to `413` (oversized) / `400` (SHA mismatch).

### Android
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/network/RemoteFileModels.kt` (new):
  - Typed models (`RemoteFileEntry`, `RemoteDirectoryListing`, `RemoteFileRoots`, `RemoteFileTransferResult`, `FileTransferProgress`) and `RemoteFilePathUtils` (`parentRelativePath`, `childRelativePath`, `buildBreadcrumbs`, `formatFileSize`, `isValidEntryName`, `buildUploadPathAndQuery`).
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/network/DroidDeskApiClient.kt`:
  - Added `listFileRoots`, `listRemoteFiles`, `createRemoteDirectory`, `renameRemoteEntry`, `deleteRemoteEntry`, streaming `uploadRemoteFile` (`setFixedLengthStreamingMode`, progress, cancellation), and streaming `downloadRemoteFile` (progress, SHA-256, cancellation) with shared `signHeaders` and `extractFriendlyError`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/MainViewModel.kt`:
  - Added `FileManagerUiState` and actions: `loadFileRoots`, `openFileDirectory`, `navigateUpDirectory`, `refreshCurrentDirectory`, `createFolder`, `renameEntry`, `deleteEntry`, `uploadFile`, `downloadFile`, `cancelActiveTransfer`, `clearFileMessages`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/FileManagerScreen.kt` (new):
  - Aurora-styled file browser with workstation status header, root alias chips, breadcrumb navigation, Upload (`ActivityResultContracts.OpenDocument`), Download (`ActivityResultContracts.CreateDocument`), New Folder / Rename / Delete confirmation dialogs, active transfer progress card with Cancel button, and empty/loading/error states.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/MainActivity.kt`:
  - Wired `DroidDeskScreen.FileManager` route, header title, and Dashboard "Remote Files" action tile; removed old placeholder composable.

### Tests
- `tests/Windows/DroidDesk.Windows.Tests/SandboxedFileManagementTests.cs` (new):
  - 14 tests covering CRUD, listing order, temp-file hiding, streaming upload/download integrity, path traversal/encoded/reserved-name rejection, oversized & SHA-mismatch cleanup, overwrite protection, concurrent uploads, and root delete/rename/unknown-root rejection.
- `src/Android/DroidDesk.Android/app/src/test/java/com/droiddesk/android/RemoteFileManagementTest.kt` (new):
  - Pure JUnit4 tests covering path/breadcrumb helpers, filename validation, size formatting, progress clamping, and `MainViewModel` folder validation & transfer cancel.

## 3. Build & Test Results
- **`dotnet build DroidDesk.slnx`**: **Succeeded** (0 errors, 16 pre-existing warnings).
- **`dotnet test DroidDesk.slnx --no-build`**:
  - `DroidDesk.Server.Tests`: 2 passed, 0 failed
  - `DroidDesk.Security.Tests`: 8 passed, 0 failed
  - `DroidDesk.Integration.Tests`: 7 passed, 0 failed
  - `DroidDesk.Windows.Tests`: 54 passed, 0 failed
- **Android (`./gradlew.bat assembleDebug testDebugUnitTest lint`)**:
  - **BUILD SUCCESSFUL** in 1m 31s (`assembleDebug`, `testDebugUnitTest`, and `lint` all passed, including `RemoteFileManagementTest`).

## 4. Runtime Verification & Remaining Limitations
- **Live BlueStacks / device runtime E2E verification**: **BLOCKED** in this environment (no running BlueStacks/Samsung device + live Control Plane HTTPS session exercised here). Do not mark live runtime E2E as passed until tested end-to-end against a running backend and Android device.
- **Note on multi-host deployment**: `DroidDesk.Server.Api` currently executes `SandboxedFileService` directly on the host where the API runs. For multi-machine WAN deployments where the Control Plane and Windows PC are separate hosts, forwarding `/files/*` commands through the authenticated Windows Agent IPC/channel should be wired in a follow-up integration step.
