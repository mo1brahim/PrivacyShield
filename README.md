# PrivacyShield

PrivacyShield is a lightweight Windows 11 system-tray utility for quickly blocking microphone access, camera access, and selected Windows tracking settings.

## Download and run

**No .NET installation or manual setup is required when using the release executable.**

1. Open the [latest release](https://github.com/mo1brahim/PrivacyShield/releases/latest).
2. Download `PrivacyShield-win-x64.exe`.
3. Run the downloaded file. Windows will ask for administrator permission because changing device and system privacy settings requires elevation.
4. Find the shield icon in the Windows notification area (system tray).

> **Platform:** Windows 11, 64-bit (x64). The published executable is self-contained and includes the .NET runtime.

If Windows SmartScreen displays an unfamiliar-app warning, verify that the file came from this repository's official GitHub Releases page before choosing whether to run it. The application is currently not code-signed.

## What it does

- **Microphone:** changes Windows microphone access permissions and mutes active recording endpoints.
- **Camera:** changes Windows camera access permissions and attempts to disable connected camera devices.
- **Tracking settings:** changes selected location, advertising ID, telemetry policy, activity-history policy, and related Windows services.
- **System tray:** use the left mouse button to toggle all protections; right-click for individual controls and startup options.
- **Single instance:** prevents multiple copies from running at the same time.

## Important behavior

- The application requires administrator permission for system-wide changes.
- Windows editions, policies, device drivers, and updates can affect which settings can be changed.
- The restore action writes Windows' enabled/allowed values; it does **not** snapshot and restore every custom value that existed before PrivacyShield was used.
- Camera device disabling is best-effort. Some cameras or drivers may not support the requested operation.
- The tray status reflects the application's saved state, not a live audit of every Windows setting. Verify important privacy settings in Windows after applying changes.

## Build from source

Building is optional. Most users should download the ready-to-run executable from Releases.

Requirements for developers:
- Windows 11 x64
- .NET 8 SDK

Run the following from the repository directory:

```powershell
dotnet build .\PrivacyShield.csproj -c Release
```

To create the same standalone executable distributed in Releases:

```powershell
.\scripts\publish.ps1
```

The output is written to `publish\win-x64\PrivacyShield.exe`.

## Development

- Project: .NET 8 Windows Forms
- External NuGet packages: none
- Target runtime for official releases: `win-x64`
- CI builds the standalone executable on pushes and pull requests to `main`.
- Pushing a version tag such as `v1.0.1` creates a GitHub Release with the executable attached.

## License

MIT. See [LICENSE](LICENSE).
