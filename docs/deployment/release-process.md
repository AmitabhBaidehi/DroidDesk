# DroidDesk Release Process

1. Run `dotnet test DroidDesk.slnx` and `dotnet list DroidDesk.slnx package --vulnerable --include-transitive`.
2. Run `.\scripts\build-release.ps1 -Version <semver>` to publish Windows Agent, Companion, Server API, and `SHA256SUMS.txt`.
3. Run `.\gradlew.bat assembleRelease testDebugUnitTest lint --no-daemon`.
