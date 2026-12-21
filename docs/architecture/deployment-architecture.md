# Deployment Architecture

## 1. Self-Hosted Components
1. **Control Plane (`DroidDesk.Server.Api`)**: Containerized ASP.NET Core service backed by SQLite (Phase 0/1), fronted by a TLS 1.3 reverse proxy.
2. **VPS / Relay (Optional for Internet Access)**: Hosts WireGuard endpoint and coturn (TURN/STUN) for CGNAT traversal.
3. **Home Gateway (Optional for Wake-on-LAN)**: Always-on low-power LAN device (e.g., Raspberry Pi) that receives authenticated wake requests from the Control Plane and broadcasts WoL magic packets on the local subnet.
4. **Windows Agent (`DroidDesk.Windows.Service`)**: Installed as a Windows Service on the managed PC.

## 2. Wake-on-LAN Limitations
- WoL magic packets are Layer-2 Ethernet broadcasts and **cannot traverse the internet or routed subnets** directly.
- Therefore, an always-on **Home Gateway** on the same L2 broadcast domain as the target Windows PC is required for remote wake.
- Fast Startup / hibernation states on Windows can also disable NIC WoL; BIOS and NIC power settings must be configured.
