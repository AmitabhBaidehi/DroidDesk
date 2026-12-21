# Threat Model

## 1. Assets to Protect
- Windows PC interactive desktop, filesystem, and command execution.
- Device private keys (Android Keystore, Windows DPAPI).
- Control-plane database (device registry, audit logs).

## 2. Key Threats & Mitigations

| Threat | Mitigation |
| :--- | :--- |
| Compromised WireGuard peer / lateral movement | Application-level mutual authentication (`IDeviceAuthenticationService`) and capability checks (`IAuthorizationPolicyService`) on every request. |
| Arbitrary remote code execution | No unrestricted PowerShell endpoint; `IAllowlistedCommandExecutor` permits only pre-approved `CommandKey` templates. |
| Path traversal in file browser | `ISandboxedFileService` requires a `RootAlias` and validates `Path.GetFullPath` stays within the sandbox root. |
| Stolen SQLite database | Private keys are never stored in SQLite; only public keys and thumbprints are persisted. |
| Stolen Android device / backup extraction | `android:allowBackup="false"` and hardware-backed Android Keystore. |
| Device compromise | `IDeviceIdentityService.RevokeDeviceAsync` immediately revokes trust and terminates active sessions. |
