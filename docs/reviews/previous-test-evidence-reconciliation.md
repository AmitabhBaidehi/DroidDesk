# DroidDesk — Previous Test Evidence Reconciliation

**Date**: 2026-12-20

## Why Previous Reports Marked Tests as Passing
1. **`.NET` Integration Tests (`Phase1EndToEndTests`, `Phase2SessionTests`)**: Used `WebApplicationFactory<Program>` with real SQLite and real ECDSA P-256 keys to test the **backend API** directly—they did **not** exercise the Android UI or Windows Companion UI.
2. **Phase 8 UI Visual Verification**: Verified that the Android Compose screens **rendered and navigated** in BlueStacks (`01-home.png` .. `08-pairing-confirmation.png`), **not** that the Android UI completed live pairing or WebRTC streaming with the Windows Agent.
3. **Windows Agent Registration**: Verified `DroidDesk.Windows.Service` registering with `DroidDesk.Server.Api` over `http://127.0.0.1:5080`, **not** end-to-end Android-to-Windows pairing.
