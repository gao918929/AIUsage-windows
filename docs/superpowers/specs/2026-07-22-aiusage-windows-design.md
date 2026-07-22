# AIUsage Windows WinUI Design

## Goal

Port AIUsage from the existing macOS SwiftUI/AppKit application to a Windows 11 native application using WinUI 3 and .NET 10. The Windows port must keep the macOS source tree as the behavioral reference while introducing a Windows-native app, core library, tests, and packaging path inside the fork.

## Scope

The first Windows port is a native Windows foundation with the same product surfaces as the macOS app:

- Dashboard, subscriptions, CPA gateway, API providers, Claude, Codex, OpenCode, usage stats, call analytics, inbox, and settings navigation.
- Account and credential storage using Windows APIs.
- AppData-backed settings and profile storage.
- Provider refresh orchestration and usage normalization contracts.
- Local proxy and CLIProxyAPI runtime contracts.
- Tray surface, close-to-tray behavior, notifications, and updater hooks.
- Build, test, and release documentation for Windows 11.

The macOS files remain in place. Windows code lives under `src/` and does not mutate the Swift/Xcode application.

## Current macOS To Windows Mapping

| macOS source | Windows equivalent |
| --- | --- |
| SwiftUI views | WinUI 3 XAML views with MVVM view models |
| AppKit app delegate and menu bar item | WinUI `App`, `MainWindow`, tray icon host, close-to-tray lifecycle |
| `UserDefaults` | JSON settings under `%AppData%\AIUsage\settings.json` |
| Keychain | DPAPI-protected credential records scoped to the current Windows user |
| `NSWorkspace` process and browser launches | `ProcessStartInfo` with shell execution |
| Sparkle | MSIX/App Installer compatible update seam plus GitHub release metadata client |
| `~/Library/Application Support/AIUsage` | `%LocalAppData%\AIUsage` for runtime data and `%AppData%\AIUsage` for user settings |
| `~/.config/aiusage` | `%UserProfile%\.config\aiusage` compatibility path plus AppData-first Windows path |
| SwiftPM `QuotaBackend` | C# `AIUsage.Core` plus later sidecar parity for proxy services |

## Architecture

The Windows solution is split into three projects:

- `AIUsage.Windows`: WinUI 3 desktop app. It owns XAML, shell navigation, windows, tray lifecycle, and user commands.
- `AIUsage.Core`: platform-neutral Windows core. It owns provider contracts, settings, credential protection, storage paths, usage normalization, runtime process contracts, and proxy configuration helpers.
- `AIUsage.Tests`: xUnit tests for core behavior that can run without WinUI build tools.

The design intentionally keeps `AIUsage.Core` free of WinUI dependencies so normal CI can validate business logic even if a runner does not have Visual Studio desktop workloads installed.

## Navigation And UX

The Windows shell mirrors the macOS sidebar sections. The first screen is the real application shell, not a landing page.

Navigation sections:

- Dashboard
- Subscriptions
- CPA Gateway
- API Providers
- Claude
- Codex
- OpenCode
- Usage Stats
- Call Analytics
- Inbox
- Settings

The proxy entries use a grouped navigation section. Settings control sidebar visibility, refresh cadence, language, theme, currency, proxy behavior, notifications, and update checks.

## Data Flow

Provider refresh follows the same conceptual flow as macOS:

1. The WinUI shell calls `DashboardViewModel.RefreshAsync`.
2. The view model delegates to `ProviderRefreshCoordinator`.
3. The coordinator reads accounts from `AccountRegistry`.
4. Provider adapters return raw usage snapshots.
5. `UsageNormalizer` converts snapshots into dashboard cards and totals.
6. View models publish immutable snapshots for WinUI binding.

Proxy and CPA runtime flow:

1. User chooses a node or CPA runtime command.
2. Core validates ports, paths, and credentials.
3. Runtime controller starts or stops the process with redacted logging.
4. Status snapshots flow back to the UI.

## Credentials And Security

Credential records are serialized separately from public account metadata. Secret payloads are protected with `ProtectedData.Protect` using `DataProtectionScope.CurrentUser`. The ciphertext is saved under `%AppData%\AIUsage\credentials.json`. Display metadata does not contain tokens, API keys, cookies, or refresh secrets.

The port keeps these rules from macOS:

- Never print raw secrets in logs.
- Keep CPA management keys separate from client keys.
- Default network exposure is loopback only.
- LAN mode is opt-in.
- Restore user-owned CLI config files from backups on deactivation.

## Storage Layout

| Path | Purpose |
| --- | --- |
| `%AppData%\AIUsage\settings.json` | User preferences |
| `%AppData%\AIUsage\credentials.json` | DPAPI ciphertext credential records |
| `%LocalAppData%\AIUsage\profiles\*.json` | Proxy node profiles |
| `%LocalAppData%\AIUsage\usage-archive\*.json` | Usage archives |
| `%LocalAppData%\AIUsage\logs\*.jsonl` | Redacted app and proxy logs |
| `%LocalAppData%\AIUsage\CLIProxyAPI` | CPA sidecar binaries, config, auth, and manifest |
| `%UserProfile%\.codex` | Codex CLI compatibility configuration |
| `%UserProfile%\.claude` | Claude Code compatibility configuration |
| `%AppData%\opencode` and `%UserProfile%\.config\opencode` | OpenCode configuration discovery |

## Provider And Proxy Parity

The Windows core starts with the provider identities and normalized dashboard model used by the README:

`codex`, `copilot`, `cursor`, `antigravity`, `kiro`, `warp`, `gemini`, `droid`, `claude`, `opencode`, `kimi`, `minimax`, `codex-cost`, and API provider link nodes.

Initial provider adapters are contract-first. Adapters that depend on browser cookies, CLI auth, or local ledgers expose concrete file discovery and credential contracts, then can be filled incrementally against the macOS implementation.

Proxy parity uses these tracks:

- Claude track: OpenAI-compatible conversion and Anthropic passthrough contracts.
- Codex track: OpenAI Responses passthrough contract and managed `config.toml` block.
- OpenCode track: managed `opencode.json` block and optional local proxy mode contract.
- CPA gateway: managed official CLIProxyAPI sidecar contract.

## Packaging And Updates

The project targets Windows 11. The app project references `Microsoft.WindowsAppSDK` and is ready for MSIX packaging. Core and tests build with the .NET SDK alone. Full WinUI packaging may require Visual Studio 2022 17.x or newer, or matching Build Tools with WinUI / Windows App SDK components on developer machines and CI.

Release artifacts:

- MSIX package for signed releases.
- Optional unpackaged developer build for local testing.
- GitHub Actions workflow that restores NuGet packages, runs core tests, and attempts a Windows app build on a Windows runner with desktop tooling.

## Testing Strategy

Core tests run first and cover:

- Windows path resolution.
- Settings load/save/default behavior.
- DPAPI credential round trip.
- Provider registry and normalization.
- Proxy config merge and restore helpers.
- Runtime command building without launching real sidecars.

WinUI tests are limited to build validation in the first port because UI automation needs a desktop session. Manual smoke checks verify sidebar navigation, theme switching, settings persistence, tray behavior, and startup.

## Risks

- Full Swift proxy conversion parity is large and will need follow-up translation tasks after the Windows foundation lands.
- WinUI builds can fail on machines without SDK workloads even when core tests pass.
- Some provider login flows depend on external CLIs and browser state; the port must keep these adapters isolated and testable.
- Windows and macOS path conventions differ, so config takeover code must be conservative and backup-first.

## Acceptance Criteria

- A top-level Windows solution exists with the WinUI app and core library under `src/`, plus tests under `tests/`.
- Core tests can run with the .NET SDK without requiring WinUI tooling.
- The WinUI app shell contains all macOS navigation sections and binds to realistic core snapshots.
- Settings and credential storage use Windows-native persistence.
- Documentation explains build prerequisites, known limitations, and migration mapping.
- Changes are committed and pushed to the fork branch.
