# DroidDesk — Phase 8 Defects & Blockers

**Date**: 2026-12-20

## Resolved
- **BLK-001 (Resolved for Emulator)**: BlueStacks ADB enabled on `127.0.0.1:6610`; `app-debug.apk` installed and launched cleanly.
- **DEF-001 (Fixed)**: `DroidDesk.Windows.Service/Program.cs` unconditionally registered `DroidDeskServiceLifetime` (`WindowsServiceLifetime`), causing `dotnet run` from CLI to fail. Guarded with `WindowsServiceHelpers.IsWindowsService()`.

## Remaining Notes
- `app-release-unsigned.apk` cannot be installed via `adb install` until `DROIDDESK_KEYSTORE_PATH` is configured for release signing.
- Physical Samsung Galaxy A52s and mobile-data/VPS/TURN testing remain **NOT TESTED**.
