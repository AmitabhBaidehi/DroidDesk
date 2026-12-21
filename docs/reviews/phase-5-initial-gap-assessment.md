# DroidDesk — Phase 5 Initial Gap Assessment

**Date**: 2026-12-20  
**Scope**: Pre-implementation gap assessment of `DroidDesk.Server.Api`, `DroidDesk.Server.Signaling`, SQLite persistence, and `infrastructure/`.

## Identified Gaps
1. **API Hardening**: `DroidDesk.Server.Api` lacks ASP.NET Core rate limiting, secure HTTP response headers (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`), and `/health/live` + `/health/ready` SQLite readiness probes.
2. **Self-Hosted Deployment**: `infrastructure/docker/`, `infrastructure/wireguard/`, and `infrastructure/deployment/` contain only placeholder `README.md`; no `Dockerfile`, `docker-compose.yml`, `Caddyfile` (TLS 1.3), `coturn` TURN config, or WireGuard peer templates exist.
3. **Operational & Threat-Model Docs**: Self-hosted VPS, WireGuard, TURN, and Phase 5 threat-model documentation are missing.
