# DroidDesk Phase 10.1.4.4 — Secure SessionRequested Device Routing

**Date**: 2026-12-20  
**Scope**: Replaced `Clients.All` broadcast with device-specific SignalR group routing (`device:{TargetWindowsDeviceId:D}`).

---

## 1. Implementation
- `src/Server/DroidDesk.Server.Signaling/ControlPlaneHub.cs`: Added `RegisterDeviceAsync(Guid deviceId)` to add the authenticated connection to `$"device:{deviceId:D}"`.
- `src/Server/DroidDesk.Server.Api/Program.cs`: Updated `v1.MapPost("/sessions", ...)` to route `"SessionRequested"` to `hubContext.Clients.Group($"device:{request.TargetWindowsDeviceId:D}")`.
- `src/Windows/DroidDesk.Windows.SessionAgent/Program.cs`: Invokes `RegisterDeviceAsync(localDeviceId)` after `hub.StartAsync()`.

## 2. Build & Test Results
- **.NET**: `dotnet test DroidDesk.slnx` — **35/35 Passed** (`Windows`: 18/18, `Security`: 8/8, `Server`: 2/2, `Integration`: 7/7).
