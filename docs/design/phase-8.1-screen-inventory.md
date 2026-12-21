# DroidDesk — Phase 8.1 Screen Inventory

## Android (`DroidDesk.Android`)
1. `WelcomePairing` (Home + Empty State + Add Workstation CTA)
2. `PairingMethod` (Step 1: QR Code vs Manual Pairing Code)
3. `QrScanner` (Step 2a: Guided QR instructions + scan/input)
4. `ManualPairing` (Step 2b: Manual 8-character pairing code + server host)
5. `PairingConfirmation` (Step 3: Workstation details + Confirm)
6. `DeviceDashboard` (Workstation telemetry + Connect)
7. `DeviceDetails` (Overview, System, Health, Security)
8. `ConnectionStatus` (Diagnostics)
9. `Settings` (Basic + collapsible Advanced Settings)
10. `RemoteDesktopViewer` (Full-bleed `SurfaceViewRenderer` + floating toolbar)

## Windows Companion (`DroidDesk.Windows.Companion`)
1. `Overview` (Service, SessionAgent, Registration, Heartbeat, Active Session)
2. `Pairing` ("Pair Mobile Device" + pairing code + expiration + instructions)
3. `Diagnostics` (Actionable IPC & service troubleshooting)
4. `Settings` (Backend URL, version)
