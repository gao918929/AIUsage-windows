# Windows Port Notes

This fork keeps the macOS app intact and adds a Windows 11 WinUI 3 foundation under `src/`.

## Current Scope

This is a Windows foundation port, not a full 1:1 macOS parity release yet. It includes the WinUI shell, navigation surfaces, core settings, DPAPI credential persistence, provider identity contracts, normalized usage models, runtime command contracts, managed config backup/restore helpers, tray wiring, CI, and build documentation.

Remaining parity work includes full provider adapters, real login/browser flows, production sidecar proxy parity, release signing/packaging, updater integration, and desktop-session UI automation.

## Prerequisites

- Windows 11
- .NET 10 SDK matching the pinned SDK in `global.json`
- Visual Studio 2022 17.x or newer, or matching Build Tools with .NET desktop development plus WinUI / Windows App SDK components
- `windows-latest` on GitHub Actions for CI

## Restore, Test, Build

From the repository root, so `dotnet` honors the SDK pinned by `global.json`:

```powershell
dotnet restore AIUsage.Windows.sln
dotnet test tests/AIUsage.Tests/AIUsage.Tests.csproj --configuration Release --no-restore
dotnet restore src/AIUsage.Windows/AIUsage.Windows.csproj -p:Platform=x64 -p:RuntimeIdentifier=win-x64
dotnet build src/AIUsage.Windows/AIUsage.Windows.csproj --configuration Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64 --no-restore
dotnet restore src/AIUsage.Windows/AIUsage.Windows.csproj -p:Platform=arm64 -p:RuntimeIdentifier=win-arm64
dotnet build src/AIUsage.Windows/AIUsage.Windows.csproj --configuration Release -p:Platform=arm64 -p:RuntimeIdentifier=win-arm64 --no-restore
```

## Notes

- The Windows app project is unpackaged, so day-to-day development builds a desktop app rather than an MSIX bundle. `WindowsPackageType=None` enables the Windows App SDK bootstrapper auto-initializer; clean deployment still needs a Windows App Runtime installation or a later self-contained/MSIX packaging plan.
- CI restores the solution, runs the core tests, restores RID-specific WinUI assets, then builds the WinUI project for x64 and arm64.
- If `dotnet build` reports missing Windows desktop tooling, install the Visual Studio Windows App SDK / WinUI components and retry.
