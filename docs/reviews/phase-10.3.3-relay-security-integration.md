# Phase 10.3.3: Distributed File Relay Security and Integration Validation

## 1. Security Findings & Fixes Applied
Auditing the Phase 10.3.2 relay uncovered **four concrete issues**, all fixed in this phase:

1. **SignalR `MaximumReceiveMessageSize` (Critical Transport Fix)**:
   - ASP.NET Core SignalR defaults to `32 KiB`, which would reject base64-encoded `64 KiB` `FileRelayChunkDto` payloads (~88 KiB + JSON envelope).
   - **Fix**: Configured `options.MaximumReceiveMessageSize = 128 * 1024;` in `src/Server/DroidDesk.Server.Api/Program.cs`.
2. **Fail-Closed Device Identity in `ControlPlaneHub` (Critical Auth Fix)**:
   - Previously, `RegisterDeviceAsync` only rejected spoofed `deviceId` when `AuthenticatedDeviceId` was present, and `ResolveAuthenticatedDeviceId()` fell back to `Context.Items["RegisteredDeviceId"]`.
   - **Fix**: `src/Server/DroidDesk.Server.Signaling/ControlPlaneHub.cs` now **fails closed**: `RegisterDeviceAsync` throws `HubException` if `AuthenticatedDeviceId` is missing OR mismatched, and `ResolveAuthenticatedDeviceId()` reads strictly from `Context.GetHttpContext()?.Items["AuthenticatedDeviceId"]`.
3. **Strict Download Chunk Sequence Validation**:
   - **Fix**: Added thread-safe `ExpectedNextChunkIndex` on `ActiveDownloadStream` in `src/Server/DroidDesk.Server.Signaling/AgentFileRelayService.cs`. Out-of-order or duplicate download chunks are rejected and fail the stream with `InvalidDataException`.
4. **Per-Device Concurrent Transfer Limits**:
   - **Fix**: Added `MaxConcurrentUploads = 4` and `MaxConcurrentDownloads = 4` in `src/Windows/DroidDesk.Windows.SessionAgent/AgentFileRelayHandler.cs` to prevent file-descriptor/disk exhaustion.

## 2. Exact Authorization Enforcement Points
- **`DeviceAuthMiddleware`**: ECDSA P-256 DER signature verification over canonical payload (`METHOD\npathAndQuery\ntimestamp\nnonce\nbodySha256Hex`), timestamp skew check, atomic nonce replay check, streaming `SHA256.HashDataAsync` body hash.
- **`AuthorizeFileRequestAsync` (`Program.cs`)**: Verifies paired/non-revoked caller and target device plus session ownership/target match when `sessionId` is provided.
- **`ControlPlaneHub`**: Fail-closed `AuthenticatedDeviceId` enforcement on `RegisterDeviceAsync`, `SubmitFileRelayResponseAsync`, and `SubmitFileDownloadChunkAsync`.
- **`AgentFileRelayService`**: Verifies `authenticatedResponderId == pending.TargetDeviceId` on responses, `(CallerDeviceId, TargetDeviceId, SessionId)` + sequential `ChunkIndex` + max chunk size on download chunks, and rejects replayed `CorrelationId`s.
- **`AgentFileRelayHandler`**: Verifies `TargetDeviceId == _localDeviceId`, `ExpiresAtUtc > UtcNow`, replay guard, optional `sessionAuthorizer`, concurrent transfer caps, sequential `ChunkIndex`, max upload size, SHA-256 checksum, and `SandboxedFileService` root/traversal/reparse-point checks.

## 3. Transport Rationale & Scaling Notes
- Outbound authenticated SignalR with bounded 64 KiB chunks (`Channel` capacity 8 = 512 KiB max buffered per download) avoids public inbound ports on Windows PCs and prevents unbounded memory growth.
- **Limitation / Scaling**: Base64 encoding adds ~33% bandwidth overhead and routes bulk bytes through the SignalR hub process. For high-throughput multi-gigabyte transfers across large fleets, a dedicated authenticated binary stream (e.g., WireGuard mTLS or TURN/direct HTTP relay) should be considered in a future architecture milestone.

## 4. Integration & Security Tests Added
- `tests/Integration/DroidDesk.Integration.Tests/Phase10RelayModeIntegrationTests.cs`:
  - `RelayMode_WhenAgentOffline_Returns503_AndNeverAccessesApiHostFilesystem`: Places a decoy `api_host_secret.txt` on the API host with `FileManagement:Mode = "Relay"`. Verifies `GET /roots`, `POST /list`, `POST /download`, and `POST /upload` ALL return `503 AGENT_OFFLINE` and never read from or write to the API host disk.
- `tests/Windows/DroidDesk.Windows.Tests/AgentFileRelaySecurityIntegrationTests.cs`:
  - `RelayService_RejectsOutOfOrderAndDuplicateDownloadChunks`
  - `AgentFileRelayHandler_EnforcesConcurrentLimits_Expiry_OutOfOrderUpload_AndUnauthorizedCancel`
  - `ConcurrentIsolatedDevices_UploadAndDownloadIndependently_MatchSha256`

## 5. Build & Test Results
- **`dotnet build DroidDesk.slnx`**: **Succeeded** (0 errors, 12 pre-existing warnings, 0 new warnings).
- **`dotnet test DroidDesk.slnx --no-build`**:
  - `DroidDesk.Server.Tests`: 2 passed, 0 failed
  - `DroidDesk.Security.Tests`: 8 passed, 0 failed
  - `DroidDesk.Windows.Tests`: **61 passed, 0 failed**
  - `DroidDesk.Integration.Tests`: **9 passed, 0 failed**
- **Android (`./gradlew.bat assembleDebug testDebugUnitTest lint`)**: **BUILD SUCCESSFUL** in 31s (0 errors).

## 6. Runtime E2E Status & Remaining Limitations
- **Live Android-to-Windows distributed E2E**: **BLOCKED** — `adb devices` reported no attached emulator/phone.
- **Live SignalR `HubConnection` test note**: The Windows `SessionAgent` connects to `ControlPlaneHub` over SignalR; automated verification in this phase validates the fail-closed hub auth, `Relay` mode `WebApplicationFactory` isolation, and multi-device concurrent relay flows. Full live multi-machine WAN testing with a physical Android device and remote VPS remains pending environment availability.
