# Windows Agent Design

## 1. Least Privilege & Service Model
`DroidDesk.Windows.Service` runs as a .NET 10 Worker Service (`DroidDeskAgent`) under a minimal-privilege service account rather than `LocalSystem` wherever possible.

## 2. Windows Session 0 Isolation
Windows Services run in **Session 0**, which is non-interactive and cannot directly capture the user's desktop (Session 1+) or inject mouse/keyboard events.
- `DroidDesk.Windows.Service` hosts core orchestration, monitoring, and control-plane connectivity.
- `DroidDesk.Windows.SessionAgent` brokers communication with an interactive user-session helper process (to be launched in the active console session in Phase 3) for `IScreenCaptureProvider` and `IInputInjector`.

## 3. Secret Storage
Local device private keys and pairing tokens are protected using `DpapiSecretStore` (`ProtectedData.Protect` with `DataProtectionScope.CurrentUser`), never stored in plaintext.
