#!/usr/bin/env bash
# Revoke a WireGuard peer from both live interface and persistent wg0.conf (idempotent).
# Usage: sudo ./wg-revoke-peer.sh <peer-public-key>
set -euo pipefail

if [ "$#" -ne 1 ]; then
  echo "Usage: $0 <peer-public-key>" >&2
  exit 1
fi

PEER_PUBKEY="$1"
WG_IF="${WG_IF:-wg0}"
WG_CONF="/etc/wireguard/${WG_IF}.conf"

if [ "${#PEER_PUBKEY}" -lt 32 ]; then
  echo "ERROR: Invalid WireGuard public key." >&2
  exit 1
fi

if [ "$(id -u)" -ne 0 ]; then
  echo "ERROR: Run as root (sudo)." >&2
  exit 1
fi

wg set "$WG_IF" peer "$PEER_PUBKEY" remove 2>/dev/null || true

if [ -f "$WG_CONF" ] && grep -qF "$PEER_PUBKEY" "$WG_CONF"; then
  cp "$WG_CONF" "${WG_CONF}.bak.$(date +%Y%m%d%H%M%S)"
  python3 - "$WG_CONF" "$PEER_PUBKEY" <<'PY'
import sys, pathlib
conf_path, pubkey = pathlib.Path(sys.argv[1]), sys.argv[2]
lines = conf_path.read_text().splitlines(keepends=True)
out, skip = [], False
for line in lines:
    if line.strip() == "[Peer]":
        skip = False
    if pubkey in line:
        while out and out[-1].strip() in ("[Peer]", "") or (out and out[-1].startswith("# Peer:")):
            out.pop()
        skip = True
        continue
    if skip and line.startswith("AllowedIPs"):
        skip = False
        continue
    if not skip:
        out.append(line)
conf_path.write_text("".join(out))
PY
  chmod 600 "$WG_CONF"
  echo "[OK] Revoked peer from ${WG_IF} and ${WG_CONF}."
else
  echo "[SKIP] Peer public key not present in ${WG_CONF}."
fi
