#!/usr/bin/env bash
# DroidDesk WireGuard Server Setup (idempotent, Ubuntu 24.04 LTS)
# Subnet: 10.66.0.0/24 (matches WireGuardPeerService.cs)
# Never commits or prints private keys to shared logs.
set -euo pipefail

WG_IF="${WG_IF:-wg0}"
WG_DIR="/etc/wireguard"
WG_CONF="${WG_DIR}/${WG_IF}.conf"
WG_ADDR="10.66.0.1/24"
WG_PORT="${WG_PORT:-51820}"

if [ "$(id -u)" -ne 0 ]; then
  echo "ERROR: Run as root (sudo)." >&2
  exit 1
fi

mkdir -p "$WG_DIR"
chmod 700 "$WG_DIR"

if [ ! -f "${WG_DIR}/${WG_IF}_private.key" ]; then
  umask 077
  wg genkey > "${WG_DIR}/${WG_IF}_private.key"
  wg pubkey < "${WG_DIR}/${WG_IF}_private.key" > "${WG_DIR}/${WG_IF}_public.key"
  echo "[OK] Generated new WireGuard server keypair."
else
  echo "[SKIP] Existing server keypair preserved."
fi

if [ ! -f "$WG_CONF" ]; then
  PRIV_KEY="$(cat "${WG_DIR}/${WG_IF}_private.key")"
  umask 077
  cat > "$WG_CONF" <<EOF
[Interface]
Address = ${WG_ADDR}
ListenPort = ${WG_PORT}
PrivateKey = ${PRIV_KEY}
# Restricted forwarding: do NOT enable unrestricted peer-to-peer masquerade.
SaveConfig = false
EOF
  chmod 600 "$WG_CONF"
  echo "[OK] Created ${WG_CONF}"
else
  echo "[SKIP] ${WG_CONF} already exists."
fi

systemctl enable "wg-quick@${WG_IF}" >/dev/null
systemctl restart "wg-quick@${WG_IF}" || systemctl start "wg-quick@${WG_IF}"
echo "[OK] WireGuard ${WG_IF} active. Public key:"
cat "${WG_DIR}/${WG_IF}_public.key"
