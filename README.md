# PrivacyShield

PrivacyShield is a lightweight Windows 11 system-tray utility for changing microphone, camera, and selected Windows privacy settings.

## Download and run

**No .NET installation or manual setup is required when using the release executable.**

1. Open the [latest release](https://github.com/mo1brahim/PrivacyShield/releases/latest).
2. Download `PrivacyShield-win-x64.exe`.
3. Run the downloaded file and approve the Windows administrator prompt.
4. Find the shield icon in the Windows notification area (system tray).

> **Platform:** Windows 11, 64-bit (x64). The release executable is self-contained and includes the .NET runtime.

If Windows SmartScreen displays an unfamiliar-app warning, verify that the file came from this repository's official GitHub Releases page before choosing whether to run it. The application is currently not code-signed.

## Features

- **Microphone:** changes Windows microphone app-access permissions. It does not change the microphone's volume or mute state.
- **Camera:** changes Windows camera app-access permissions and attempts to disable connected camera devices through Windows Device Management.
- **Privacy settings:** changes selected location, advertising ID, telemetry policy, and activity-history policy registry values.
- **Dashboard:** opens automatically when PrivacyShield starts, with clear controls for microphone, camera, tracking, and startup behavior.\n- **System tray:** left-click the shield icon to reopen the dashboard; right-click for quick controls and startup options.
- **Single instance:** prevents multiple copies from running at the same time.

## Important limitations

- Administrator permission is required for system-wide changes.
- Windows editions, organization policies, device drivers, and Windows updates can affect which settings are available.
- Turning protection off writes Windows access settings to **Allow/enabled**. It does **not** restore the exact values that existed before PrivacyShield was used. Check and reconfigure any custom privacy settings afterward.
- PrivacyShield does not change Windows service startup types or stop telemetry/location services.
- Camera device disabling is best-effort. If Windows cannot disable or re-enable a camera, the app reports an error and keeps the pending device ID for another restore attempt.
- The tray icon reflects the app's saved operation state, not a live audit of every Windows setting. Verify important settings in Windows after applying changes.
- If an operation fails partway through, some settings may already have changed. The app displays an error; inspect Windows privacy settings before retrying.

## Build from source

Building is optional. Most users should download the ready-to-run executable from Releases.

Developer requirements:
- Windows 11 x64
- .NET 8 SDK

Build:

```powershell
dotnet build .\PrivacyShield.csproj -c Release
```

Publish the standalone executable:

```powershell
.\scripts\publish.ps1
```

The output is written to `publish\win-x64\PrivacyShield.exe`.

## Development

- Project: .NET 8 Windows Forms
- External NuGet packages: none
- Official release target: `win-x64`
- GitHub Actions builds the standalone executable on pushes and pull requests to `main`.
- Pushing a version tag such as `v1.0.1` creates a GitHub Release with the executable attached.

## License

MIT. See [LICENSE](LICENSE).
