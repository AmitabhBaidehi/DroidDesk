# DroidDesk Phase 8.2 — Known Limitations & Defects

1. **Physical Camera QR Scanning on BlueStacks**:
   - **Status**: `BLOCKED` (Emulator limitation)
   - **Details**: BlueStacks does not have a physical camera pointed at the Windows Companion screen, so live camera QR scanning cannot be executed on the emulator. Manual pairing code / bootstrap entry is used on emulator; physical camera QR scanning remains deferred to physical Samsung Galaxy A52s testing.

2. **Physical Mobile-Data / Remote Internet Pairing**:
   - **Status**: `NOT TESTED`
   - **Details**: BlueStacks testing was performed over local `adb reverse` (`localhost:56317`). Remote internet / WireGuard pairing is deferred to physical device testing.
