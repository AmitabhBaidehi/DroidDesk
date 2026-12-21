# Windows Installation & Upgrade Guide

1. Build release artifacts: `.\scripts\build-release.ps1`
2. Run as Administrator: `.\infrastructure\windows\install-service.ps1`
   - Installs `DroidDesk.Windows.Service.exe` and `DroidDesk.Windows.SessionAgent.exe` into `%ProgramFiles%\DroidDesk\Agent`.
   - Registers `DroidDeskAgent` with `Automatic` startup and `sc.exe failure` crash recovery.
3. Uninstall: `.\infrastructure\windows\uninstall-service.ps1` (pass `-PurgeData` to remove binaries).
