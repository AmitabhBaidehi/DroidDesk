# Phase 10.2.2: Input Security and Reliability Hardening

## 1. Summary
Hardened the Android-to-Windows remote input pipeline from Phase 10.2.1 against unauthorized/cross-session injection, malformed/schema-violating DataChannel messages, stale/duplicate events, and stuck mouse/keyboard state on disconnect or session replacement.

## 2. Exact Changed Files & Methods

### Windows & Shared
- `src/Windows/DroidDesk.Windows.ScreenCapture/WebRtcMediaSession.cs`:
  - Added `InputChannelLabel = "droiddesk-input"` and `MaxInputMessageBytes = 4096`.
  - Rejects/closes unexpected DataChannels whose `label != "droiddesk-input"`.
  - Rejects messages with `data.Length > MaxInputMessageBytes` **before** UTF-8 string decoding.
  - Emits `OnDataChannelStateChanged(false)` in `Dispose()` when closing an open channel.
- `src/Windows/DroidDesk.Windows.SessionAgent/RemoteInputMessageParser.cs`:
  - Enforces strict per-type property allowlists (`MousePointerProperties`, `MouseButtonProperties`, `ScrollProperties`, `KeyProperties`) with optional non-negative `"seq"`.
  - Uses `JsonDocumentOptions { MaxDepth = 4 }` and rejects duplicate JSON keys.
  - Enforces strict `button` allowlist (`"left"` / `"right"` for `mouse_click`; `"left"` only for `mouse_down` / `mouse_up`).
  - Enforces `VirtualKeyCode` range `1..254` and `ScrollDelta` range `-1200..1200` (non-zero).
  - Added overload returning `out long? sequenceNumber`.
- `src/Windows/DroidDesk.Windows.Input/WindowsInputInjector.cs`:
  - Added thread-safe `_stateLock` around session and pressed-input state.
  - `ActivateSession`: rejects `Guid.Empty` or non-positive display bounds, rejects revoked sessions, and calls `ReleaseAllPressedInputsLocked()` before replacing a prior session.
  - `RevokeSession(Guid)`: marks session revoked and releases any held mouse/key inputs.
  - `DeactivateSession()` / `ReleaseAllPressedInputs()`: automatically releases held left mouse button (`MOUSEEVENTF_LEFTUP`) and held virtual keys (`KEYEVENTF_KEYUP`), tracking `IsLeftButtonDown`, `PressedKeyCount`, `TotalReleasedOnCleanup`, and `IsSessionRevoked(Guid)`.
  - `DispatchInputAsync`: validates `Enum.IsDefined(input.InputType)`, active non-revoked matching `SessionId`, display bounds, `VirtualKeyCode` (`1..254`), and `ScrollDelta` (`-1200..1200`, non-zero).
- `src/Windows/DroidDesk.Windows.SessionAgent/RemoteDesktopPipeline.cs`:
  - Added optional `Func<Guid, bool>? isSessionAuthorized` constructor parameter for server/agent-side authorization checks.
  - Subscribed to `OnDataChannelStateChanged` and `OnConnectionStateChanged` to call `ReleaseAllPressedInputs()` on DataChannel close or PeerConnection `disconnected`/`failed`/`closed`.
  - Added monotonic `seq` rejection (`seq.Value <= _lastSequenceNumber`) inside `_inputLock`.
  - Tracks `_sessionActive` so stopped/disposed pipelines reject all incoming messages.
  - Unsubscribes all three events in `Dispose()`.

### Android
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/ui/MainViewModel.kt`:
  - Added monotonic `inputSequence` (`AtomicLong`) included as `"seq"` in pointer and key payloads; reset on disconnect.
  - Tightened `sendKeyInput` allowlist to `keyCode in 1..254`.
  - Tracks `activeMouseDownPoint` and `pressedKeys` under `inputStateLock`.
  - Added `onDataChannelStateChanged(DataChannel.State)` and `releaseAllActiveInputs(sendOverChannel)`.
  - Releases active inputs on `disconnectRemoteSession()` (best-effort over open channel before `dispose()`) and clears tracking on `FAILED`/`DISCONNECTED`/`CLOSED` or DataChannel `CLOSING`/`CLOSED`.
- `src/Android/DroidDesk.Android/app/src/main/java/com/droiddesk/android/MainActivity.kt` (`RemoteDesktopViewerScreen`):
  - Passed `onDataChannelStateChanged = { viewModel.onDataChannelStateChanged(it) }` to `AndroidWebRtcClient`.
  - Called `viewModel.releaseAllActiveInputs(sendOverChannel = true)` in `DisposableEffect.onDispose`.

### Tests
- `tests/Windows/DroidDesk.Windows.Tests/RemoteInputPipelineTests.cs`:
  - Extended `TryParseAndValidate_RejectsMalformedUnauthorizedAndInvalidInputs` with `deltaY: 1201`, `keyCode: 255`, `mouse_down` with `button: "right"`, unknown property `"extra"`, duplicate key `"x"`, and negative `"seq"`.
  - Added `WindowsInputInjector_ReleasesStuckInputsOnDisconnectOrSessionReplacement`.
  - Added `WindowsInputInjector_RejectsInvalidKeyScrollAndEnumValues`.
  - Added `TryParseAndValidate_ParsesOptionalSequenceNumber`.
- `src/Android/DroidDesk.Android/app/src/test/java/com/droiddesk/android/RemoteInputPipelineTest.kt`:
  - Added checks for `keyCode = 255` rejection, `onDataChannelStateChanged(CLOSED)`, and `releaseAllActiveInputs(sendOverChannel = false)`.

## 3. Verification Results
- **`dotnet test DroidDesk.slnx`**:
  - `DroidDesk.Server.Tests`: 2 passed, 0 failed
  - `DroidDesk.Security.Tests`: 8 passed, 0 failed
  - `DroidDesk.Integration.Tests`: 7 passed, 0 failed
  - `DroidDesk.Windows.Tests`: 40 passed, 0 failed
- **Android (`./gradlew.bat assembleDebug testDebugUnitTest lint`)**:
  - **BUILD SUCCESSFUL** in 1m 17s (`assembleDebug`, `testDebugUnitTest`, and `lint` all passed, including `RemoteInputPipelineTest`).

## 4. Remaining Limitations & Live E2E Status
- **Live E2E delivery**: **BLOCKED** (no live Android emulator/device + Windows desktop WebRTC ICE session executed in this environment).
- **Server-side session lookup hook**: `RemoteDesktopPipeline` now accepts `Func<Guid, bool>? isSessionAuthorized` and `WindowsInputInjector` supports `RevokeSession(Guid)`, but wiring that delegate to a live Control Plane revocation feed remains part of end-to-end deployment integration.
