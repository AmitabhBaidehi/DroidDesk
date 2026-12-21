# WebRTC Session Flow (Phase 2)

```mermaid
sequenceDiagram
    participant A as Android Client
    participant S as Control Plane (API + SignalR)
    participant W as Windows SessionAgent

    A->>S: POST /api/v1/sessions (Signed)
    S-->>A: 201 Created (SessionId)
    A->>S: GET /api/v1/sessions/{id}/ice-servers
    S-->>A: STUN / TURN Config
    A->>S: SignalR SendSignalingMessageAsync (SDP Offer)
    S->>W: ReceiveSignalingMessage (SDP Offer)
    W->>S: SignalR SendSignalingMessageAsync (SDP Answer + ICE)
    S->>A: ReceiveSignalingMessage (SDP Answer + ICE)
    A<-->W: DTLS-SRTP Media + DataChannel Input
    A->>S: DELETE /api/v1/sessions/{id}
    S-->>A: 204 NoContent
```
