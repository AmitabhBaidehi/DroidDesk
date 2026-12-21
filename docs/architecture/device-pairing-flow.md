# Device Pairing Flow (Phase 1)

```mermaid
sequenceDiagram
    participant W as Windows Agent
    participant S as Control Plane (API + SQLite)
    participant A as Android Client

    W->>S: POST /api/v1/devices/register (PublicKeyBase64)
    S-->>W: 201 Created (DeviceId, PendingPairing)
    W->>S: POST /api/v1/devices/pair/challenge (Signed)
    S-->>W: 200 OK (PairingSessionId, ChallengeToken, ExpiresAtUtc)
    Note over W: Displays QR with QrPairingBootstrapDto
    A->>W: Scans QR Code
    A->>S: POST /api/v1/devices/register (Android PublicKeyBase64)
    A->>S: POST /api/v1/devices/pair (ChallengeToken + Android Signature)
    S-->>A: 200 OK (AwaitingApproval)
    Note over W: User confirms pairing on Windows PC
    W->>S: POST /api/v1/devices/pair/approve (PairingSessionId + Windows Signature)
    S-->>W: 200 OK (Paired = true)
```
