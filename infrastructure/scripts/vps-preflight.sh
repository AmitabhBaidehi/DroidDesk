#!/usr/bin/env bash
# DroidDesk VPS Preflight Check (Ubuntu 24.04 LTS / compatible)
set -euo pipefail

echo "=== DroidDesk VPS Preflight Check ==="
[ -f /etc/os-release ] && . /etc/os-release
echo "OS: ${PRETTY_NAME:-unknown}"

for cmd in docker wg wg-quick ufw curl; do
  if command -v "$cmd" >/dev/null 2>&1; then
    echo "[OK] $cmd found"
  else
    echo "[MISSING] $cmd is not installed"
  fi
done

if docker compose version >/dev/null 2>&1; then
  echo "[OK] docker compose plugin found"
else
  echo "[MISSING] docker compose plugin"
fi

echo "Disk (/): $(df -h / | awk 'NR==2{print $4 " free of " $2}')"
echo "Memory:   $(free -h | awk '/Mem:/{print $7 " available of " $2}')"
echo "=== Done ==="
