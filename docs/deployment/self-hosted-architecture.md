# Self-Hosted Architecture (Phase 5)

- **Control Plane**: `DroidDesk.Server.Api` behind Caddy TLS 1.3 reverse proxy, backed by SQLite (`/data/droiddesk.db`).
- **Private Mesh**: WireGuard (`10.66.0.0/24`) connecting VPS Hub (`10.66.0.1`), Windows Agent (`10.66.0.10`), Android Client (`10.66.0.20`), and Home WoL Gateway (`10.66.0.30`).
- **Media Relay**: `coturn` STUN/TURN on UDP/TCP `3478` for CGNAT traversal.
- **Zero-Trust Boundary**: WireGuard membership never grants application-level authorization; ECDSA P-256 proof-of-possession is required on every API call.
