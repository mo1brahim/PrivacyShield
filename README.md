# PrivacyShield

PrivacyShield is a lightweight Windows 11 desktop and system-tray utility for managing microphone permissions, camera permissions and devices, and selected Windows privacy and telemetry settings.

## Key Features

- **Ready-to-Run Executable:** Distributed as a self-contained `PrivacyShield.exe` for Windows 11 (x64). No .NET runtime installation or external setup is required.
- **Visible Dashboard + System Tray:** Opens directly to a modern Light/Dark Windows 11 interface with dedicated sections for **Dashboard**, **Microphone**, **Camera**, **Windows Privacy**, **Activity Log**, and **Settings**.
- **Microphone Control:** Blocks or restores Windows app-access permissions for microphones without altering microphone volume or mute state.
- **Camera Control:** Tracks Windows camera app permissions separately from physical Camera-class devices. Devices disabled by PrivacyShield stay in a retryable restore list until Windows confirms they are enabled.
- **Windows Privacy & Telemetry:** Manages Windows location access, Advertising ID, `AllowTelemetry` policy, and Activity History publishing (`PublishUserActivities`).
- **True Backup & Restore:** Captures your existing Windows Registry values (including whether a key originally existed and its exact type) before making changes, and restores them when turned off—without overwriting manual changes you made outside PrivacyShield.
- **Verified System State:** Reads live Windows Registry values and connected camera devices so you can compare PrivacyShield's state against the actual Windows configuration.
- **Single Instance:** Launching `PrivacyShield.exe` while it is already running brings the existing window to the foreground instead of opening duplicate instances.

## System Requirements

- **Operating System:** Windows 11, 64-bit (x64)
- **Privileges:** Administrator rights (prompted automatically via UAC on launch)
- **Runtime:** None required when using the release `PrivacyShield.exe`

## Download and Run

1. Open the [latest release](https://github.com/mo1brahim/PrivacyShield/releases/latest) on GitHub.
2. Download **`PrivacyShield.exe`** and the optional **`PrivacyShield.exe.sha256`** checksum file.
3. (Optional) Verify the download in PowerShell from the download folder:
   ```powershell
   (Get-FileHash .\PrivacyShield.exe -Algorithm SHA256).Hash.ToLower()
   Get-Content .\PrivacyShield.exe.sha256
   ```
   The two hash values must match.
4. Double-click `PrivacyShield.exe` and approve the Windows Administrator (UAC) prompt.
5. The PrivacyShield window opens automatically, and a shield icon appears in the Windows system tray.

> **SmartScreen Notice:** `PrivacyShield.exe` is currently not code-signed. If Windows SmartScreen displays an unrecognized app warning, verify that you downloaded the file from the official GitHub Releases page for this repository before choosing whether to run it.

## Usage Guide

- **Dashboard:** View overall protection status, administrator status, and verified Windows settings, or toggle all protections at once.
- **Microphone / Camera / Windows Privacy:** Inspect each managed registry key, view connected camera devices, and toggle individual categories.
- **Activity Log:** Review timestamped operation results, warnings, and errors from the current session.
- **Settings:** Configure **Run at Windows startup**, **Minimize to system tray on close**, **Light / Dark theme**, or exit the application cleanly.
- **System Tray:** Left-click or double-click the shield icon to open or restore the main window. Right-click for quick toggles and **Exit**.

## What Each Privacy Operation Changes

| Category | Windows Setting / Registry Path | When Blocked | When Restored |
| :--- | :--- | :--- | :--- |
| **Microphone** | `HKLM` & `HKCU\...\CapabilityAccessManager\ConsentStore\microphone\Value` | `"Deny"` | Restores saved original value (or deletes if absent) |
| **Camera (Apps)** | `HKLM` & `HKCU\...\CapabilityAccessManager\ConsentStore\webcam\Value` | `"Deny"` | Restores saved original value (or deletes if absent) |
| **Camera (Hardware)** | Connected devices under Windows class `Camera` (`pnputil.exe`) | `/disable-device` | `/enable-device` for each device disabled by PrivacyShield |
| **Location** | `HKLM` & `HKCU\...\CapabilityAccessManager\ConsentStore\location\Value` | `"Deny"` | Restores saved original value (or deletes if absent) |
| **Advertising ID** | `HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo\Enabled` | `0` (`DWORD`) | Restores saved original value (or deletes if absent) |
| **Telemetry Policy** | `HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\AllowTelemetry` | `0` (`DWORD`) | Restores saved original value (or deletes if absent) |
| **Activity History** | `HKLM\SOFTWARE\Policies\Microsoft\Windows\System\PublishUserActivities` | `0` (`DWORD`) | Restores saved original value (or deletes if absent) |

## Restore Behavior and Limitations

- **Original Value Preservation:** Before blocking a setting, PrivacyShield saves its original Windows Registry value, type (`String` or `DWord`), and whether it existed to `%APPDATA%\PrivacyShield\state.json`.
- **Manual External Edits:** If you manually change a setting in Windows Settings or Registry Editor after PrivacyShield blocked it, PrivacyShield detects the external change during restore and skips overwriting your manual choice (logging a warning).
- **Legacy State Upgrade:** If you upgraded from an earlier version of PrivacyShield without saved original values, turning protection off sets standard Windows defaults (`Allow` / `1`) and logs a notice.
- **Windows Edition Limits:** Setting `AllowTelemetry` to `0` (Security/Off) is fully enforced only on Windows Enterprise/Education editions; Windows Home and Pro may still send basic required diagnostic data.
- **Camera Device Disabling:** Uses `pnputil.exe` for devices in the `Camera` class. PrivacyShield verifies a device's status after an enable request. If a driver rejects the request, a device is unplugged, or Windows reports it remains disabled, the app preserves the device ID and error for retry. Dismissing a pending device only removes PrivacyShield's reminder; it does not enable the device.
- **Windows Services:** PrivacyShield intentionally does **not** modify Windows service startup types.

## Security Considerations

- All external commands (`pnputil.exe`) are executed directly with `UseShellExecute = false`, explicit `ArgumentList` entries (no shell interpolation), and a 10-second timeout.
- State files are written atomically via temporary file replacement. Corrupted or empty `state.json` files are backed up (`state.json.corrupt.<timestamp>`) rather than silently discarded or crashing the application.
- Concurrent operations are serialized to prevent state corruption.

## Troubleshooting

- **"Access denied" or Registry Errors:** Ensure you approved the UAC administrator prompt when launching `PrivacyShield.exe`.
- **Camera Fails to Re-enable / Exit Code 50:** Windows reports that the device or driver does not support the requested operation. Open **Device Manager > Cameras**, enable the device if Windows offers that action, and reconnect it if it is a USB camera. Then return to PrivacyShield, click **Refresh Devices**, and use **Retry Restore Camera**. The app keeps the device pending until Windows reports it enabled. If you dismiss the pending entry, PrivacyShield stops tracking it but the device may remain disabled.
- **Camera Device Still Active:** Open the **Camera** tab and click **Refresh Devices** to compare app-access permission with physical device status.
- **Corrupted State File Warning:** PrivacyShield automatically backs up unreadable `state.json` files in `%APPDATA%\PrivacyShield\` and starts safely without crashing.

## Build and Test (Developers)

Requirements:
- Windows 11 x64 (for running the desktop UI)
- .NET 8 SDK

Build and run automated tests:

```powershell
dotnet build .\PrivacyShield.csproj -c Release
dotnet test .\tests\PrivacyShield.Tests\PrivacyShield.Tests.csproj -c Release
```

Publish the standalone executable:

```powershell
.\scripts\publish.ps1
```

The standalone executable is written to `publish\win-x64\PrivacyShield.exe`.

## License

MIT. See [LICENSE](LICENSE).

