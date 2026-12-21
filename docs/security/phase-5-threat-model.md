# Phase 5 Threat Model

- **Public API Exposure**: Mitigated by ASP.NET Core rate limiting (120 req/min), security headers (`nosniff`, `DENY`, `no-referrer`), and `DeviceAuthMiddleware` (ECDSA P-256 + `AuthNonces` replay protection).
- **WireGuard Peer Abuse**: Mitigated by zero-trust application-level authentication; a compromised WireGuard peer still cannot authenticate without a valid, non-revoked ECDSA P-256 keypair.
- **TURN Relay Abuse**: Mitigated by `--lt-cred-mech` authentication and issuing ICE configs only to authenticated session participants.
