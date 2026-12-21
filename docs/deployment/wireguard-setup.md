# WireGuard Setup

Use `infrastructure/wireguard/wg0.conf.template` on the VPS Hub:
- Generate keypairs with `wg genkey | tee privatekey | wg pubkey > publickey`.
- Assign unique `/32` peer IPs (`10.66.0.10` Windows, `10.66.0.20` Android, `10.66.0.30` Home Gateway).
- Never store or transmit WireGuard private keys through the DroidDesk API.
