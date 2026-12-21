# DroidDesk — Phase 0.1 Audit & Remediation Report

**Date**: 2026-12-20  
**Scope**: Full repository inspection, architecture & security audit, NuGet vulnerability remediation, Android Gradle wrapper & build verification, test quality audit, and documentation reconciliation.

---

## 1. Executive Summary

Phase 0 established a clean, modular monorepo for DroidDesk across `.NET 10` (Shared, Server, Windows Agent, and 4 test projects) and Android (Kotlin + Jetpack Compose + Android Keystore).

During this Phase 0.1 audit, we identified and remediated **three significant issues**:
1. **Solution File Completeness**: `DroidDesk.slnx` only referenced `DroidDesk.Contracts.csproj` (due to `dotnet sln add` folder-name collision), causing solution-level `dotnet build` / `dotnet test` / `dotnet list package` to skip 17 of 18 projects.
2. **High-Severity NuGet Vulnerabilities (`NU1903`)**: `DroidDesk.Server.Api` resolved transitive `Microsoft.OpenApi 2.0.0` (`GHSA-v5pm-xwqc-g5wc`) and `SQLitePCLRaw.lib.e_sqlite3 2.1.11` (`GHSA-2m69-gcr7-jv3q`). Upgrading `Microsoft.AspNetCore.OpenApi` and `Microsoft.Data.Sqlite` to `10.0.16` eliminated both vulnerabilities.
3. **Sandbox Path Prefix Bypass (High Security Finding)**: `SandboxedFileService.ResolveSafePath` used `StartsWith(normalizedRoot)` without a trailing directory separator, allowing a sibling directory prefix bypass (e.g., `DropSecret` matching `Drop`).

---

## 2. Architecture Findings

- **Dependency Direction**: Clean. `DroidDesk.Contracts` and `DroidDesk.Protocol` have zero dependencies on Server or Windows. Windows capability implementations depend only on `DroidDesk.Windows.Contracts`.
- **Session 0 Isolation**: Properly modeled via `ISessionBroker` (`DroidDesk.Windows.SessionAgent`) and stubs for `IScreenCaptureProvider` / `IInputInjector`.
- **DI & Error Handling**: `DroidDesk.Server.Api` configures OpenAPI, SignalR, `UseExceptionHandler` returning `ApiErrorResponse`, and `X-Correlation-ID` middleware.
- **SQLite Persistence**: `Microsoft.Data.Sqlite` is referenced, but schema/repositories are **Not implemented** (planned for Phase 1).

---

## 3. Security Findings

| Severity | Finding | Status |
| :--- | :--- | :--- |
| **High** | `SandboxedFileService.ResolveSafePath` lacked trailing separator check, enabling sibling-directory prefix bypass. | **Fixed** in `SandboxedFileService.cs` + regression test added. |
| **Medium** | `DpapiSecretStore` uses `DataProtectionScope.CurrentUser` without explicit file ACLs on the `.dpapi` directory. | **Documented** (Phase 1 hardening: apply explicit `FileSecurity` ACLs). |
| **Low** | `DroidDesk.Server.Api` has no authentication middleware yet (only `/api/v1/health` and `ControlPlaneHub` skeleton exist). | **Expected for Phase 0**; must be enforced before Phase 1 endpoints are exposed. |

---

## 4. Dependency Vulnerability Findings

- **Before**: `dotnet list src\Server\DroidDesk.Server.Api\DroidDesk.Server.Api.csproj package --vulnerable --include-transitive` reported:
  - `Microsoft.OpenApi 2.0.0` (High — `GHSA-v5pm-xwqc-g5wc`)
  - `SQLitePCLRaw.lib.e_sqlite3 2.1.11` (High — `GHSA-2m69-gcr7-jv3q`)
- **Remediation**: Updated `Microsoft.AspNetCore.OpenApi` and `Microsoft.Data.Sqlite` from `10.0.0` to `10.0.16`.
- **After**: `dotnet list` reports **0 vulnerable packages**.

---

## 5. Android Build Findings

- `gradle-wrapper.properties` was present, but `gradlew`, `gradlew.bat`, and `gradle-wrapper.jar` were missing.
- Generated the Gradle `8.9` wrapper in `src/Android/DroidDesk.Android/` and verified compatibility with AGP `8.7.3` and Kotlin `2.0.21`.

---

## 6. Test Quality Findings

- Existing tests verified allowlisted command execution, path traversal, `/api/v1/health`, and `ProtocolEnvelope`.
- **Added**:
  - Sibling-directory prefix bypass test (`SandboxedFileService_RejectsSiblingPrefixBypass`)
  - DTO `DataAnnotations` validation test (`RegisterDeviceRequest_FailsValidationWhenDeviceNameTooShort`)
  - `X-Correlation-ID` propagation test (`GetHealth_PropagatesProvidedCorrelationId`)

---

## 7. Remaining Risks & Phase 0 Readiness

- **Remaining Risks**:
  - Server authentication/authorization middleware and SQLite repositories are not yet implemented (Phase 1).
  - Windows Service ACLs for DPAPI secret files should be hardened in Phase 1.
- **Readiness**: **Ready for Phase 1** pending your explicit approval.
