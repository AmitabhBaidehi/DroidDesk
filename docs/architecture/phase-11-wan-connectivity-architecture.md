# DroidDesk — Phase 11 WAN Connectivity Architecture

**Status:** Architecture & Infrastructure Foundation (Local Validation Only — Live VPS WAN Testing Pending External Infrastructure)

## 1. Network Topology

```text
  ┌─────────────────────────┐          ┌──────────────────────────────────────────────┐
  │   Android Client App    │          │         Self-Hosted Linux VPS (Ubuntu)       │
  │  • ECDSA Keystore ID    │  HTTPS   │  • Caddy 2 (TLS 1.2/1.3, 443/tcp, 80/tcp)   │
  │  • WG Peer 10.66.0.20   ├─────────►│  • DroidDesk.Server.Api (internal :8080)     │
  │    (optional VPN path)  │  WSS     │    - FileManagement:Mode = Relay             │
  └───────────┬─────────────┘          │    - SQLite /data/droiddesk.db               │
              │                        │  • SignalR ControlPlaneHub                   │
              │  UDP 51820 (WG)        │  • Coturn (3478 tcp/udp, 49152-49252 udp)    │
              └───────────────────────►│  • WireGuard wg0 (10.66.0.1/24)              │
                                       └──────────────────────▲───────────────────────┘
                                                              │
                                           UDP 51820 (WG) + HTTPS/WSS (Relay)
                                                              │
                                       ┌──────────────────────┴───────────────────────┐
                                       │     Windows 10/11 PC (Home / Office LAN)     │
                                       │  • DroidDesk.Windows.SessionAgent            │
                                       │  • ECDSA Device ID (DPAPI-protected)         │
                                       │  • WG Peer 10.66.0.10/32 (keepalive 25s)     │
                                       │  • NO public inbound ports opened            │
                                       └──────────────────────────────────────────────┘
```

## 2. Component Responsibilities

| Component | Responsibility | Exposure |
|---|---|---|
| **Caddy** | Automatic ACME HTTPS, security headers, reverse proxy to `droiddesk-api:8080` (REST + SignalR WebSockets) | Public `80/tcp` (redirect), `443/tcp` |
| **DroidDesk.Server.Api** | ECDSA device auth, pairing, session auth, SignalR relays (files, commands, telemetry, power), SQLite persistence | Internal Docker network only (`expose: 8080`) |
| **WireGuard (`wg0`)** | Encrypted private overlay (`10.66.0.0/24`) with unique per-device keypairs and `/32` peer isolation | Public `51820/udp` |
| **Coturn** | STUN/TURN relay for WebRTC remote desktop when direct P2P ICE fails across symmetric NATs | Public `3478/tcp+udp`, `49152-49252/udp` |
| **Windows SessionAgent** | Initiates outbound persistent authenticated SignalR connection to VPS; executes files, commands, telemetry, power, screen capture & input | **Zero inbound public ports** |
| **Android Client** | ECDSA-signed HTTPS/WSS client with strict TLS validation (no bypasses) and WebRTC viewer | Outbound only |

## 3. Port & Firewall Matrix

| Port / Protocol | Service | Public Internet | Action |
|---|---|---|---|
| `443/tcp` | Caddy HTTPS / SignalR WSS | Allowed | **ALLOW** (rate-limited at API) |
| `80/tcp` | Caddy ACME HTTP-01 challenge & HTTPS redirect | Allowed | **ALLOW** |
| `51820/udp` | WireGuard VPN (`wg0`) | Allowed | **ALLOW** |
| `3478/tcp,udp` | Coturn STUN/TURN | Allowed | **ALLOW** |
| `49152-49252/udp` | Coturn media relay range | Allowed | **ALLOW** |
| `22/tcp` | SSH (admin only) | Restricted IP recommended | **RESTRICT** |
| `8080/tcp` | DroidDesk API internal | **NEVER** | **DENY** |
| `3389/tcp,udp` | Windows RDP | **NEVER** | **DENY** |
| `7/udp, 9/udp` | Public Wake-on-LAN | **NEVER** | **DENY** |

## 4. Trust Boundaries & Security Controls

1. **Zero public Windows exposure:** `SessionAgent` connects outbound only; no port forwarding is required on the home router.
2. **Least-privilege WireGuard:**
   - Dedicated `10.66.0.0/24` subnet (aligned with `WireGuardPeerService.cs`).
   - Unique keypair per peer; server stores **public keys only** in SQLite (`WireGuardPeers`).
   - Client templates restrict `AllowedIPs = 10.66.0.1/32` by default (VPS hub only) — no unrestricted peer-to-peer forwarding or full-tunnel hijack.
   - Peer revocation removes the peer both from live `wg0` and persistent `wg0.conf`, and sets `IsRevoked = 1` in SQLite.
3. **End-to-end device authentication:** WireGuard secures the network transport; **ECDSA device signing** (`DeviceAuthMiddleware`) and fail-closed `ControlPlaneHub` authorization remain mandatory on every request.
4. **Relay-only production API:** `FileManagement__Mode=Relay` guarantees the VPS never accesses its own host filesystem or executes remote commands/power actions locally.
5. **Key storage:** Windows keys protected via DPAPI; Android keys protected in Android Keystore; VPS private keys stored with `chmod 600` outside git.
6. **TLS integrity:** No certificate validation bypasses on Android or Windows for VPS deployments.

## 5. Network Switching & Reconnection

- Android detects network transitions (Wi-Fi ↔ mobile data) and surfaces connection loss honestly without assuming a WireGuard config implies an active tunnel.
- SignalR uses exponential reconnect backoff; `SessionAgent` re-registers its authenticated device ID and cleanly cancels in-flight relays on disconnect (`OnDisconnectedAsync`).
- `PersistentKeepalive = 25` on WireGuard client peers preserves NAT mappings across mobile carrier and home router timeouts.

## 6. Deferred: Wake-on-LAN Gateway

A powered-off Windows PC cannot hold a SignalR or WireGuard session. Future Phase 11.x Wake-on-LAN requires an always-on LAN peer (`10.66.0.30/32`, matching `wg0.conf.template`) that receives an authenticated wake request over WireGuard and broadcasts the magic packet locally — never exposing UDP 7/9 publicly.
