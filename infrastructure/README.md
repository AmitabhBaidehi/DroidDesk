# Infrastructure

This directory contains deployment, networking, and observability configurations for DroidDesk:

- `docker/` — Container definitions for the self-hosted ASP.NET Core backend and relay services.
- `wireguard/` — WireGuard peer configuration templates and network topology documentation.
- `deployment/` — Systemd, reverse-proxy (TLS 1.3), and environment templates.
- `monitoring/` — OpenTelemetry, Prometheus, and health-check configurations.

> **Phase 0 Note**: These directories are structural placeholders; production manifests will be added in later phases.
