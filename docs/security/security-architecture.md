# Security Architecture

## 1. Core Security Principles
- **Mutual Device Authentication**: Every device (Android, Windows Agent, Home Gateway) has an asymmetric keypair. Private keys never leave Android Keystore or Windows DPAPI.
- **Zero-Trust Transport**: A valid WireGuard tunnel or TLS 1.3 connection **never** grants application-level authorization. Every control-plane request and session action is authenticated and authorized.
- **No Plaintext Secrets**: SQLite stores only public keys, key thumbprints, and non-sensitive metadata—never private keys or plaintext tokens.
- **No Custom Cryptography**: Only standard platform libraries (`System.Security.Cryptography`, Windows DPAPI, Android Keystore) are used.

## 2. Capability-Based Authorization
- Sessions are scoped to explicit `RequestedCapabilities` (e.g., `monitoring`, `files`, `commands`, `desktop`, `power`).
- `IAllowlistedCommandExecutor` rejects any command not in the explicit allowlist.
- `ISandboxedFileService` restricts file access to configured `RootAlias` directories and blocks `..` traversal and absolute paths.
- `IAuditLogger` records all pairing, session, command, and revocation events with `CorrelationId`.
