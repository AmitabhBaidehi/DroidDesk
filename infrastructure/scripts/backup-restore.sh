#!/usr/bin/env bash
# Backup DroidDesk SQLite DB and WireGuard config (restricted permissions).
# Usage: sudo ./backup-restore.sh backup <dest-dir>
set -euo pipefail

ACTION="${1:-backup}"
DEST="${2:-/var/backups/droiddesk}"
TS="$(date +%Y%m%d-%H%M%S)"

if [ "$ACTION" != "backup" ]; then
  echo "Usage: $0 backup <dest-dir>" >&2
  echo "Restore: stop containers, copy droiddesk.db back into droiddesk_data volume, chmod 600 wg0.conf." >&2
  exit 1
fi

mkdir -p "$DEST"
chmod 700 "$DEST"

if [ -d /etc/wireguard ]; then
  umask 077
  tar -czf "${DEST}/wireguard-${TS}.tar.gz" -C /etc wireguard
  echo "[OK] Backed up /etc/wireguard -> ${DEST}/wireguard-${TS}.tar.gz"
fi

API_CONTAINER="$(docker compose -f infrastructure/docker/docker-compose.yml ps -q droiddesk-api 2>/dev/null || true)"
if [ -n "$API_CONTAINER" ]; then
  docker cp "${API_CONTAINER}:/data/droiddesk.db" "${DEST}/droiddesk-${TS}.db"
  chmod 600 "${DEST}/droiddesk-${TS}.db"
  echo "[OK] Backed up SQLite DB -> ${DEST}/droiddesk-${TS}.db"
else
  echo "[INFO] droiddesk-api container not running; skipped DB copy."
fi
