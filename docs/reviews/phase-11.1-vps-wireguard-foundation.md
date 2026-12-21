# DroidDesk — Phase 11.1: Self-Hosted VPS & WireGuard Infrastructure

**Date:** 2026-12-21  
**Status:** **LOCAL VALIDATION PASS — LIVE WAN DEPLOYMENT PENDING EXTERNAL VPS**

> **Important:** No VPS credentials or external Ubuntu server were provided in this environment. All Docker, Caddy, Coturn, WireGuard, and firewall artifacts are complete and locally verified, but **real internet/WAN connectivity is NOT marked verified**.

---

## 1. Architecture & Documentation

- Created **`docs/architecture/phase-11-wan-connectivity-architecture.md`** covering:
  - Complete topology (Android ↔ VPS Caddy / API / SignalR / Coturn / WireGuard ↔ Windows `SessionAgent`).
  - Component responsibilities and exposure boundaries.
  - Least-privilege port & firewall matrix (explicitly denying `8080/tcp`, RDP `3389`, and public WoL `7/9`).
  - Trust boundaries, ECDSA device signing retention, DPAPI / Android Keystore key storage, `FileManagement__Mode=Relay`, and strict TLS validation.
  - Network switching & reconnection semantics (`PersistentKeepalive = 25`, SignalR backoff).
  - Deferred Wake-on-LAN gateway architecture (`10.66.0.30/32`).

---

## 2. Files Created & Updated

### Docker / Reverse Proxy / TURN
- `infrastructure/docker/docker-compose.yml` — Hardened with `FileManagement__Mode=Relay`, `droiddesk-api` container healthcheck (`/api/v1/health/live`), Caddy `depends_on: service_healthy`, persistent `caddy_config` volume, and bounded Coturn relay range (`49152-49252`) with `--no-cli`.
- `infrastructure/docker/Caddyfile` — Added `encode gzip zstd`, `Strict-Transport-Security`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, and `-Server`.
- `infrastructure/docker/.env.example` — Placeholder environment template (no real secrets).

### WireGuard Templates (Aligned to `10.66.0.0/24` in `WireGuardPeerService.cs`)
- `infrastructure/wireguard/wg0.conf.template` — Existing VPS hub template (`10.66.0.1/24`, port `51820/udp`).
- `infrastructure/wireguard/windows-agent-wg.conf.template` — Windows Agent peer (`10.66.0.10/32`, `AllowedIPs = 10.66.0.1/32`, `PersistentKeepalive = 25`).
- `infrastructure/wireguard/android-client-wg.conf.template` — Android client peer (`10.66.0.20/32`, `AllowedIPs = 10.66.0.1/32`, `PersistentKeepalive = 25`).

### Reproducible VPS Scripts (`infrastructure/scripts/`)
- `vps-preflight.sh` — Ubuntu 24.04 prerequisite check (`docker`, `compose`, `wg`, `wg-quick`, `ufw`, `curl`, disk/RAM).
- `wg-setup.sh` — Idempotent `wg0` server init with `chmod 700 /etc/wireguard` & `chmod 600` private keys (no unrestricted peer-to-peer masquerade).
- `wg-add-peer.sh` — Validates unique `/32` IP in `10.66.0.2-250/32`, prevents duplicate key/IP, backs up `wg0.conf`, applies live via `wg set`.
- `wg-revoke-peer.sh` — Removes peer from live `wg0` and persistent `wg0.conf` (idempotent, creates backup).
- `ufw-configure.sh` — Least-privilege UFW firewall allowing only `80/tcp`, `443/tcp`, `51820/udp`, `3478/tcp+udp`, `49152:49252/udp`, SSH (restrict source IP in production); explicitly denies `8080/tcp`, `3389/tcp+udp`, and `7/9/udp`.
- `health-check.sh` — Checks Compose status, HTTPS `/api/v1/health/live` & `/ready`, and `wg show wg0`.
- `backup-restore.sh` — Restricted-permission backup helper for `/etc/wireguard` and SQLite `droiddesk.db`.

---

## 3. Local Validation Results

| Check | Result |
|---|---|
| Infrastructure file presence & structure | **PASS** (18 files inspected/created under `infrastructure/`) |
| Private key leak scan across `infrastructure/` | **PASS** (zero real private keys; placeholder comments only) |
| `docker compose config` CLI | **SKIPPED** (`docker` CLI is not installed on this Windows workstation) |
| `.NET` & Android application code | Unchanged since Phase 10.6.1 (**95/95 `.NET` tests PASS**, Android `assembleDebug testDebugUnitTest lint` **BUILD SUCCESSFUL**) |
| Live VPS / external WAN connectivity | **NOT RUN** (no VPS provisioned yet) |

---

## 4. Exact External Prerequisites for Live VPS Deployment (Phase 11.2)

1. Provision an Ubuntu 24.04 LTS VPS (e.g., 1 vCPU / 2 GB RAM) with a public IPv4 address.
2. Point a DNS `A` record (e.g., `droiddesk.yourdomain.com`) to the VPS IP.
3. Run `infrastructure/scripts/vps-preflight.sh`, install Docker Engine + WireGuard + UFW if missing.
4. Copy `infrastructure/docker/.env.example` → `infrastructure/docker/.env` with strong generated `TURN_USERNAME` / `TURN_CREDENTIAL`.
5. Run `sudo ./infrastructure/scripts/wg-setup.sh` and `sudo ./infrastructure/scripts/ufw-configure.sh`.
6. Deploy backend stack: `docker compose -f infrastructure/docker/docker-compose.yml up -d --build`.
7. Generate unique keypairs locally on Windows and Android; register public keys via `wg-add-peer.sh` and `WireGuardPeerService`.
8. Run `health-check.sh` and test real external-network Android ↔ VPS ↔ Windows E2E (pairing, video, input, files, commands, monitoring, power).

---

## 5. Phase 11.1.1: Infrastructure Validation & Deployment Hardening

**Date:** 2026-12-21  
**Status:** **STATIC VALIDATION PASS — CONTAINER/SHELL-CLI VALIDATION BLOCKED (TOOLS NOT INSTALLED ON HOST)**

### 5.1 Validator Probe (Actual Environment)
| Tool | Status |
|---|---|
| `docker` / Docker Compose v2 | **MISSING** |
| `caddy` | **MISSING** |
| `shellcheck` | **MISSING** |
| `bash` | **MISSING** |
| `wsl` | Binary present, **no Linux distro installed** (`wsl -l -v` reports WSL not installed) |
| `python` (`C:\Python314\python.exe` + `PyYAML`) | **FOUND** (used for static YAML/template/script validation) |

Per strict honesty rules, `docker compose config`, `caddy validate`, `bash -n`, and `shellcheck` are **NOT** marked passed; they must be run on the target Ubuntu 24.04 VPS or a Linux CI runner before deployment.

### 5.2 Real Hardening Issues Found & Fixed
1. **Healthcheck binary mismatch (`Dockerfile.server` & `docker-compose.yml`):** `droiddesk-api` healthcheck previously called `wget`, which is not guaranteed in `mcr.microsoft.com/dotnet/aspnet:10.0`. Installed `curl` cleanly in `Dockerfile.server` (`--no-install-recommends`, apt cache removed) and updated the healthcheck to `curl -fsS http://127.0.0.1:8080/api/v1/health/live`.
2. **Fail-fast required secrets (`docker-compose.yml`):** Changed `${DROIDDESK_DOMAIN}`, `${TURN_USERNAME}`, and `${TURN_CREDENTIAL}` to `${VAR:?set VAR}` so Compose refuses to boot with blank credentials.
3. **Coturn SSRF/relay hardening (`docker-compose.yml`):** Added `--no-multicast-peers` and `--no-loopback-peers` alongside `--no-cli` and bounded relay range `49152-49252`.
4. **Public-key length validation (`wg-revoke-peer.sh`):** Added guard rejecting empty or `<32`-char inputs before modifying `wg0.conf`.

### 5.3 Static Validation Results (`PyYAML` + Python Audit)
```text
PASS: docker-compose.yml YAML, required env vars, curl healthcheck, coturn SSRF hardening
PASS: Caddyfile balanced braces & security headers
PASS: WireGuard templates valid, unique server peer IPs=['10.66.0.10/32', '10.66.0.20/32', '10.66.0.30/32']
PASS: All 7 shell scripts have LF endings, bash shebang, and set -euo pipefail
```

### 5.4 Exact Commands to Run on Ubuntu 24.04 VPS / Linux CI
```bash
bash -n infrastructure/scripts/*.sh
shellcheck infrastructure/scripts/*.sh
docker compose -f infrastructure/docker/docker-compose.yml --env-file infrastructure/docker/.env.example config --quiet
caddy validate --config infrastructure/docker/Caddyfile --adapter caddyfile
```
