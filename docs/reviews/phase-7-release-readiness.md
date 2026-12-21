# DroidDesk — Phase 7 Release Readiness

**Date**: 2026-12-20  
**Recommendation**: **READY FOR PHASE 8 (Physical End-to-End Testing)**

---

## 1. Release Artifacts & Scripts
- `scripts/build-release.ps1` publishes Windows Agent (`Service` + `SessionAgent` co-located), `Companion`, `Server.Api`, and `SHA256SUMS.txt`.
- `infrastructure/windows/install-service.ps1` & `uninstall-service.ps1` manage `DroidDeskAgent` installation, `sc.exe failure` recovery, upgrades, and uninstall.
- `infrastructure/docker/docker-compose.yml` + `Caddyfile` + `wg0.conf.template` + `.env.example` provide self-hosted VPS deployment.
- Android `app/build.gradle.kts` supports R8/ProGuard release builds and env-var signing.

## 2. Physical Testing Pending (Phase 8)
- Same Wi-Fi & mobile data (STUN/TURN) WebRTC VP8 streaming, Win32 `SendInput`, `install-service.ps1` on Windows 11, and `app-release.apk` on Samsung Galaxy A52s.
