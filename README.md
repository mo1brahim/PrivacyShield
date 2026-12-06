# PrivacyShield

A lightweight, open-source Windows 11 system tray kill-switch that blocks your **Microphone**, **Camera**, and **Windows Tracking/Telemetry** with a single click.

## Features
- **One-Click Toggle**: Left-click the tray shield icon to lock or restore everything at once.
  - **Green Shield**: Normal mode.
  - **Red Shield**: Privacy Shield active (Mic, Camera, and Tracking blocked).
- **Microphone Kill-Switch**: Denies Windows CapabilityAccessManager (`ConsentStore\microphone`) and mutes all active audio capture endpoints via Core Audio COM.
- **Camera Kill-Switch**: Denies `ConsentStore\webcam` and disables connected camera hardware via `pnputil.exe`.
- **Tracking & Telemetry Blocker**: Disables Location access (`lfsvc`), Advertising ID, Windows Telemetry (`DiagTrack`, `dmwappushservice`, `AllowTelemetry=0`), and Activity History publishing.
- **Zero Bloat**: Native .NET 8 WinForms tray app (~12 MB RAM, 0% idle CPU).

## Requirements
- Windows 11 (64-bit)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (to build from source)
- Administrator privileges (requested automatically via `app.manifest` for hardware & service toggles)

## Build & Run
```powershell
dotnet build -c Release
dotnet run -c Release
```

To publish a single standalone `.exe` for GitHub Releases:
```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## License
MIT License - see [LICENSE](LICENSE).
