# Component Design

## 1. Shared (`src/Shared/`)
- **`DroidDesk.Contracts`**: Versioned (`v1`) request/response DTOs, validation attributes, and JSON schemas.
- **`DroidDesk.Protocol`**: `ProtocolEnvelope<TPayload>` wrapping payloads with `RequestId`, `CorrelationId`, and `ApiVersion`.

## 2. Server (`src/Server/`)
- **`DroidDesk.Server.Contracts`**: Security and domain interfaces (`IDeviceIdentityService`, `IDevicePairingService`, `IDeviceAuthenticationService`, `IAuthorizationPolicyService`, `ISessionManager`, `IAuditLogger`).
- **`DroidDesk.Server.Signaling`**: `ControlPlaneHub` (SignalR) for session signaling and presence.
- **`DroidDesk.Server.Api`**: ASP.NET Core Web API host with OpenAPI, correlation ID middleware, and centralized exception handling.

## 3. Windows Agent (`src/Windows/`)
- **`DroidDesk.Windows.Contracts`**: OS-isolating interfaces (`ISecretStore`, `ISystemMonitor`, `IAllowlistedCommandExecutor`, `ISandboxedFileService`, `ISessionBroker`, `IScreenCaptureProvider`, `IInputInjector`).
- **`DroidDesk.Windows.Core`**: `DpapiSecretStore` using Windows DPAPI.
- **`DroidDesk.Windows.Monitoring`**: CPU, memory, disk, and process telemetry.
- **`DroidDesk.Windows.Commands`**: Allowlisted command executor (no unrestricted PowerShell).
- **`DroidDesk.Windows.Files`**: Sandboxed file service with root-alias resolution and traversal protection.
- **`DroidDesk.Windows.ScreenCapture` / `Input`**: Phase 0 stubs.
- **`DroidDesk.Windows.SessionAgent`**: Session 0 to interactive desktop broker.
- **`DroidDesk.Windows.Service`**: .NET 10 Worker Service host.

## 4. Android (`src/Android/DroidDesk.Android/`)
- Kotlin + Jetpack Compose + MVVM (`MainViewModel` with `StateFlow`) + `AndroidKeystoreIdentityManager`.
