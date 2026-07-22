# Windows Port Notes

This fork keeps the macOS app intact and adds a Windows 11 WinUI 3 foundation under `src/`.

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
dotnet build src/AIUsage.Windows/AIUsage.Windows.csproj --configuration Release --no-restore
```

## Notes

- The Windows app project is unpackaged, so day-to-day development builds a desktop app rather than an MSIX bundle.
- CI is intentionally narrow: restore the solution, run the core tests, then build the WinUI project.
- If `dotnet build` reports missing Windows desktop tooling, install the Visual Studio Windows App SDK / WinUI components and retry.
