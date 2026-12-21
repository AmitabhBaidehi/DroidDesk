# ADR-004: Device Identity and Pairing

- **Status**: Accepted
- **Context**: Network-level WireGuard membership does not imply application-level authorization, and private keys must never be stored in plaintext.
- **Decision**:
  - Each device generates an asymmetric keypair stored in **Windows DPAPI** (`DpapiSecretStore`) or **Android Keystore** (`AndroidKeystoreIdentityManager`).
  - Only public keys and thumbprints are registered with the Control Plane.
  - Pairing uses out-of-band pairing codes combined with signed cryptographic challenges (`IDevicePairingService`).
- **Consequences**: Mutual device authentication is enforced independently of WireGuard, and SQLite compromise does not leak private keys.
