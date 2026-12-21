#!/usr/bin/env bash
# Least-privilege UFW firewall configuration for DroidDesk VPS.
# Explicitly denies public RDP (3389), internal API (8080), and public WoL (7/9).
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
  echo "ERROR: Run as root (sudo)." >&2
  exit 1
fi

ufw default deny incoming
ufw default allow outgoing

# Restrict SSH (replace with your admin IP CIDR in production!)
ufw allow OpenSSH comment "Admin SSH (restrict source IP in production)"

# Caddy HTTPS + ACME redirect
ufw allow 80/tcp comment "Caddy ACME HTTP-01"
ufw allow 443/tcp comment "Caddy HTTPS / SignalR WSS"

# WireGuard VPN
ufw allow 51820/udp comment "WireGuard VPN wg0"

# Coturn STUN/TURN & bounded media relay range
ufw allow 3478/tcp comment "Coturn STUN/TURN TCP"
ufw allow 3478/udp comment "Coturn STUN/TURN UDP"
ufw allow 49152:49252/udp comment "Coturn relay media"

# Explicit denials for clarity
ufw deny 8080/tcp comment "Internal API never public"
ufw deny 3389/tcp comment "Never expose RDP"
ufw deny 3389/udp comment "Never expose RDP"
ufw deny 7/udp comment "Never expose public WoL"
ufw deny 9/udp comment "Never expose public WoL"

ufw --force enable
ufw status verbose
