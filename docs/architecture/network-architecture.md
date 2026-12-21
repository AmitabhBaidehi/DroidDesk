# Network Architecture

## 1. Transport Layers
- **Control Plane**: HTTPS (TLS 1.3) and WebSockets (SignalR) over a private WireGuard mesh.
- **Media Plane (Planned)**: WebRTC (DTLS-SRTP) for low-latency desktop video and input data channels.

## 2. CGNAT Considerations
Home broadband connections frequently sit behind Carrier-Grade NAT (CGNAT), preventing direct inbound connections to the Windows PC or home gateway.
- **Outbound-Only Control Connections**: Both the Windows Agent and Home Gateway establish outbound persistent connections to the self-hosted Control Plane / VPS.
- **ICE / STUN / TURN**: WebRTC uses ICE with a self-hosted TURN relay on the VPS when direct P2P hole-punching fails.

## 3. VPS and Relay Responsibilities
When deployed on a public VPS, the relay node:
- Terminates WireGuard peer tunnels for roaming Android clients.
- Hosts TURN/STUN for WebRTC media fallback.
- **Zero-Trust Boundary**: The VPS relay cannot decrypt application-level signed payloads or bypass mutual device authentication.
