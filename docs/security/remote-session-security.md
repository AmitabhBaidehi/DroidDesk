# Remote Session Security (Phase 2)

- **Single Active Session**: `SessionManagerService` enforces at most one active remote session per Windows device.
- **Authenticated Signaling**: All session creation, termination, and ICE config endpoints require ECDSA P-256 proof-of-possession.
- **Input Bounds & Session Checks**: `WindowsInputInjector` rejects all input when no authorized session is active or when coordinates fall outside active display bounds.
- **No Stealth Mode / UAC Bypass**: Remote sessions are explicitly tracked and terminable by the local user; UAC secure desktop is not bypassed.
