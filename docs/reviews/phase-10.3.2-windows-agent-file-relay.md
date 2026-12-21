# Phase 10.3.2: Windows Agent File Operation Relay

## 1. Objective & Transport Selection
Extends Phase 10.3 remote file management to **distributed deployments** where the Control Plane API (`DroidDesk.Server.Api`) and the paired Windows PC run on separate hosts behind NAT/firewalls.

**Transport selected**: **Authenticated outbound SignalR (`ControlPlaneHub`) with bounded 64 KiB chunked streaming and backpressure.**
- Requires **zero public inbound ports** on the Windows PC.
- Reuses the existing TLS/SignalR control-plane connection and authenticated device identity.
- Uses bounded `Channel<FileRelayChunkDto>` (`capacity = 8`, max 512 KiB buffered per active download) so memory usage is strictly bounded even for large transfers.
- Preserves co-located single-host mode (`FileManagement:Mode = "Local"`, default) while adding distributed mode (`FileManagement:Mode = "Relay"`).
- **No silent fallback**: when `FileManagement:Mode == "Relay"` and the target Windows Agent is offline, endpoints return **`503 Service Unavailable` (`AGENT_OFFLINE`)** instead of touching the API host's local filesystem.

## 2. Architecture & Data Flow
```
Android → Server API (/api/v1/devices/{id}/files/*)
  → DeviceAuthMiddleware + AuthorizeFileRequestAsync
  → [Mode == "Relay"] AgentFileRelayService (correlation tracking, replay guard, device isolation)
  → ControlPlaneHub (ReceiveFileRelayRequest / SubmitFileRelayResponseAsync / SubmitFileDownloadChunkAsync)
  → Windows SessionAgent (AgentFileRelayHandler: target check, expiry, replay, session authorizer)
  → SandboxedFileService (root alias allowlist, canonical path + reparse-point checks, atomic finalize)
  → Paired Windows PC filesystem
```

## 3. Files Changed / Added
- `src/Shared/DroidDesk.Contracts/v1/FileRelayContracts.cs` (new):
  - `FileRelayOperationType`, `FileRelayRequestDto`, `FileRelayResponseDto`, `FileRelayChunkDto`, `FileRelayUploadBeginDto`, `FileRelayUploadCommitDto`, `FileRelayDownloadBeginDto`, `FileRelayCancelDto`.
- `src/Server/DroidDesk.Server.Signaling/AgentFileRelayService.cs` (new):
  - Agent connection registry (`RegisterAgentConnection`, `UnregisterConnection`, reconnect replacement without clobbering newer connections).
  - Correlation ID replay protection, timeout handling, disconnect cancellation, and strict `authenticatedResponderId == pending.TargetDeviceId` enforcement.
  - Bounded-capacity `OpenDownloadStream` + `DeliverDownloadChunkAsync` enforcing `(CallerDeviceId, TargetDeviceId, SessionId)` ownership and max chunk size (`64 KiB`).
- `src/Server/DroidDesk.Server.Signaling/ControlPlaneHub.cs`:
  - Registers agent connections in `RegisterDeviceAsync`, cleans up in `OnDisconnectedAsync`.
  - Added `SubmitFileRelayResponseAsync` and `SubmitFileDownloadChunkAsync`, deriving sender identity from authenticated hub context rather than trusting client-supplied IDs.
- `src/Windows/DroidDesk.Windows.SessionAgent/AgentFileRelayHandler.cs` (new):
  - Wraps `SandboxedFileService` directly on the Windows PC.
  - Enforces target device match, expiration, replay rejection, optional agent-side `sessionAuthorizer`, sequential `ChunkIndex`, max chunk/upload size, SHA-256 verification, atomic `File.Move`, and `.droiddesk-relay-tmp-*` cleanup on hash mismatch, cancel, or disconnect (`HandleDisconnect()`).
- `src/Windows/DroidDesk.Windows.SessionAgent/Program.cs` & `.csproj`:
  - Wired `SandboxedFileService`, `AgentFileRelayHandler`, `ReceiveFileRelayRequest`, `Reconnecting`/`Closed` cleanup, and `Reconnected` re-registration.
- `src/Server/DroidDesk.Server.Api/Program.cs`:
  - Registered `AgentFileRelayService` singleton.
  - Added `IsRelayMode`, `MapRelayError`, and `TryDispatchRelayAsync` across all `/api/v1/devices/{id}/files/*` endpoints (`roots`, `list`, `metadata`, `mkdir`, `rename`, `delete`, `upload`, `download`).
- `tests/Windows/DroidDesk.Windows.Tests/AgentFileRelayTests.cs` (new) & `.csproj`:
  - Tests agent registration/disconnect/reconnect, device-specific routing, spoofed-response rejection, replay rejection, request timeout, large 200 KiB chunked streaming upload/download with SHA-256 verification, cross-session chunk rejection, target mismatch, hash-mismatch cleanup, and mid-upload disconnect cleanup.

## 4. Build & Test Results
- **`dotnet build DroidDesk.slnx`**: **Succeeded** (0 errors, 16 pre-existing warnings, 0 new warnings).
- **`dotnet test DroidDesk.slnx --no-build`**:
  - `DroidDesk.Server.Tests`: 2 passed, 0 failed
  - `DroidDesk.Security.Tests`: 8 passed, 0 failed
  - `DroidDesk.Integration.Tests`: 8 passed, 0 failed
  - `DroidDesk.Windows.Tests`: **58 passed, 0 failed** (includes 4 new test methods in `AgentFileRelayTests`)
- **Android (`./gradlew.bat assembleDebug testDebugUnitTest lint`)**: **BUILD SUCCESSFUL** in 27s (0 errors).

## 5. Runtime E2E Status & Limitations
- **Live BlueStacks / device E2E**: **BLOCKED** — `adb devices` reported no attached emulator or device.
- **Note on agent-side session authorizer**: `AgentFileRelayHandler` supports an optional `Func<Guid, Guid, bool>? sessionAuthorizer`; wiring that to a live Control Plane session-revocation token/feed is recommended for full zero-trust production deployments.
