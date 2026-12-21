# DroidDesk Phase 9 — Windows Companion UX Specification (Vibrant Aurora)

**Platform**: WPF (`DroidDesk.Windows.Companion`) + System Tray (`NotifyIcon`)  
**Design Principle**: Native Windows desktop experience using DroidDesk's **Vibrant Aurora** Light (`#F3F5FC` / `#FFFFFF`) and Dark (`#090D16` / `#111827`) themes—never a stretched mobile UI.

---

## 1. Visual & Navigation Architecture
- **Modern Navigation Sidebar**: Left rail (`Overview`, `Pair Mobile Device`, `Connected Devices`, `Diagnostics`, `Settings`) with Cobalt/Violet active indicator and full keyboard navigation.
- **Overview**: Aurora-accented Workstation Hero Card, colorful CPU/RAM/Disk health rings, active session indicator, and plain-English guided service recovery.
- **Left Navigation Rail**: `Overview`, `Pair Mobile Device`, `Connected Devices`, `Diagnostics`, `Settings`.
- **System Tray**: Quick status tooltip, `Open DroidDesk`, `Disconnect Active Session`, `Exit Companion`.

## 2. Screen Specifications
1. **Overview**:
   - Clear workstation status card (Online/Offline, Registration status, Active Remote Session indicator).
   - **Guided Recovery**: If `DroidDeskAgent` Windows Service is not running, show a plain-English banner ("Workstation Agent is stopped") with a one-click **Start / Install Service** action instead of raw pipe names.
2. **Pair Mobile Device**:
   - One-click `Generate Pairing Code` -> displays QR code + 6-digit code + countdown timer.
   - `PendingApprovalPanel`: Highlights incoming mobile device name/ID with `Approve` and `Reject` buttons.
3. **Connected Devices**: List of paired Android devices with `Revoke` action (confirmation dialog).
4. **Diagnostics**: Human-readable health checks (Control Plane reachability, last poll timestamp, pending count, last error) with `Copy Diagnostics` button.
5. **Settings**: Control Plane URL (`Backend:BaseUrl`), Start with Windows toggle, Theme (Light/Dark/System).
