# VPS Deployment Guide

1. Provision a Linux VPS (Ubuntu 24.04 LTS) with Docker & Docker Compose.
2. Open firewall ports: `80/tcp`, `443/tcp` (Caddy TLS), `3478/tcp+udp` (`coturn`), `51820/udp` (WireGuard). **Never** expose RDP `3389` or WoL `7/9` publicly.
3. Copy `infrastructure/deployment/.env.example` to `.env` and set `DROIDDESK_DOMAIN`, `TURN_USERNAME`, and `TURN_CREDENTIAL`.
4. Run `docker compose -f infrastructure/docker/docker-compose.yml up -d --build`.
5. Verify `https://<DROIDDESK_DOMAIN>/api/v1/health/ready`.
