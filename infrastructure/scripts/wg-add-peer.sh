#!/usr/bin/env bash
# Register a new WireGuard peer with an explicit unique /32 IP.
# Usage: sudo ./wg-add-peer.sh <peer-name> <peer-public-key> <peer-ip-cidr>
# Example: sudo ./wg-add-peer.sh win-desktop <BASE64_PUBKEY> 10.66.0.10/32
set -euo pipefail

if [ "$#" -ne 3 ]; then
  echo "Usage: $0 <peer-name> <peer-public-key> <peer-ip-cidr>" >&2
  exit 1
fi

PEER_NAME="$1"
PEER_PUBKEY="$2"
PEER_IP="$3"
WG_IF="${WG_IF:-wg0}"
WG_CONF="/etc/wireguard/${WG_IF}.conf"

if [ "$(id -u)" -ne 0 ]; then
  echo "ERROR: Run as root (sudo)." >&2
  exit 1
fi

if ! [[ "$PEER_IP" =~ ^10\.66\.0\.([2-9]|[1-9][0-9]|1[0-9]{2}|2[0-4][0-9]|250)/32$ ]]; then
  echo "ERROR: Peer IP must be a unique /32 in 10.66.0.2-250/32." >&2
  exit 1
fi

if grep -qF "$PEER_PUBKEY" "$WG_CONF"; then
  echo "[SKIP] Public key already registered in ${WG_CONF}."
  exit 0
fi

if grep -qF "AllowedIPs = ${PEER_IP}" "$WG_CONF"; then
  echo "ERROR: IP ${PEER_IP} is already assigned in ${WG_CONF}." >&2
  exit 1
fi

cp "$WG_CONF" "${WG_CONF}.bak.$(date +%Y%m%d%H%M%S)"
cat >> "$WG_CONF" <<EOF

# Peer: ${PEER_NAME}
[Peer]
PublicKey = ${PEER_PUBKEY}
AllowedIPs = ${PEER_IP}
EOF

wg set "$WG_IF" peer "$PEER_PUBKEY" allowed-ips "$PEER_IP"
echo "[OK] Registered peer '${PEER_NAME}' at ${PEER_IP}."
