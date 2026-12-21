# DroidDesk — Phase 2.3.3 Native WinRT Graphics Capture & Direct3D11 Verification

**Date**: 2026-12-20  
**Scope**: Replacement of GDI `Graphics.CopyFromScreen` with native WinRT `GraphicsCaptureItem`, `Direct3D11CaptureFramePool`, `GraphicsCaptureSession`, and `Vortice.Direct3D11` (`3.6.2`) staging texture acquisition.

---

## 1. Native APIs Used
- **WinRT**: `Windows.Graphics.Capture.GraphicsCaptureItem` (via `IGraphicsCaptureItemInterop.CreateForMonitor`), `Direct3D11CaptureFramePool.CreateFreeThreaded`, `GraphicsCaptureSession`.
- **Direct3D11 (`Vortice.Direct3D11 3.6.2`)**: `D3D11.D3D11CreateDevice`, `CreateDirect3D11DeviceFromDXGIDevice`, `ID3D11Texture2D` staging texture, `Map`/`Unmap` with `RowPitch`-aware copy into BGRA32.

## 2. Windows Session Compatibility & Limitations
- WGC runs in the interactive user session (`SessionAgent`), never Session 0.
- UAC secure desktop and locked workstation screens are not captured (OS security boundary).
- Physical Android streaming test: **NOT EXECUTED**.
