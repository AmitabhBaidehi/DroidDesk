# ADR-002: Communication Architecture

- **Status**: Accepted
- **Context**: Control-plane commands, device presence, and WebRTC signaling have different latency and reliability requirements than live desktop video.
- **Decision**:
  - Use **ASP.NET Core Web API + SignalR** over TLS 1.3 / WireGuard for control-plane operations and WebRTC signaling.
  - Use **WebRTC** (planned Phase 3) for low-latency remote desktop video and input data channels.
- **Consequences**: Clean separation of control plane and media plane; CGNAT traversal supported via outbound SignalR connections and ICE/TURN.
