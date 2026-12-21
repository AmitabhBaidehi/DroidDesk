#!/usr/bin/env bash
# DroidDesk VPS Health & Readiness Check
set -euo pipefail

DOMAIN="${DROIDDESK_DOMAIN:-localhost}"
echo "=== Checking DroidDesk Services ==="
docker compose -f infrastructure/docker/docker-compose.yml ps

echo "--- API Live ---"
curl -sfS "https://${DOMAIN}/api/v1/health/live" || echo "[WARN] HTTPS live check failed"
echo ""
echo "--- API Ready ---"
curl -sfS "https://${DOMAIN}/api/v1/health/ready" || echo "[WARN] HTTPS ready check failed"
echo ""
echo "--- WireGuard ---"
wg show wg0 2>/dev/null || echo "[INFO] wg0 not running on this host"
