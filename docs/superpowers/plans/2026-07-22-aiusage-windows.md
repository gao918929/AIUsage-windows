# AIUsage Windows WinUI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the first native Windows 11 WinUI 3 port foundation for AIUsage inside the fork.

**Architecture:** Add a C# solution at the repository root with a WinUI shell under `src/`, a testable `AIUsage.Core` library, and xUnit tests. Keep the Swift/macOS source tree unchanged and use it as the behavioral reference while Windows-specific storage, credentials, runtime, and packaging live in new files.

**Tech Stack:** .NET 10, C# 14, WinUI 3, Windows App SDK 2.3.1, xUnit, CommunityToolkit.Mvvm.

---

## File Structure

- Create `global.json` to pin the .NET SDK feature band used by the Windows port.
- Create `AIUsage.Windows.sln` as the solution file.
- Create `Directory.Build.props` for nullable, analyzers, deterministic builds, and shared version metadata.
- Create `src/AIUsage.Core/AIUsage.Core.csproj` for the testable core library.
- Create `src/AIUsage.Core/Models/*.cs` for provider, dashboard, settings, credentials, proxy, and runtime models.
- Create `src/AIUsage.Core/Services/*.cs` for path resolution, JSON settings, DPAPI credentials, provider registry, normalization, proxy config, and process command planning.
- Create `src/AIUsage.Windows/AIUsage.Windows.csproj` for the WinUI app.
- Create `src/AIUsage.Windows/App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, and `MainWindow.xaml.cs` for the app shell.
- Create `src/AIUsage.Windows/ViewModels/*.cs` for shell, dashboard, settings, and runtime view models.
- Create `src/AIUsage.Windows/Views/*.xaml` and `.cs` for dashboard, providers, proxy pages, stats, call analytics, inbox, and settings.
- Create `src/AIUsage.Windows/Assets/*` by copying app icon assets from the macOS asset catalog where compatible.
- Create `tests/AIUsage.Tests/AIUsage.Tests.csproj` and focused xUnit test files.
- Create `docs/WINDOWS_PORT.md` with build, run, package, and limitation notes.
- Modify `.gitignore` for .NET, WinUI, MSIX, and local SDK artifacts.
- Modify `README.zh-CN.md` and `README.md` to mention the Windows branch status without replacing macOS install instructions.

## Task 1: Core Contracts And Tests

**Files:**
- Create: `src/AIUsage.Core/AIUsage.Core.csproj`
- Create: `src/AIUsage.Core/Models/AppSection.cs`
- Create: `src/AIUsage.Core/Models/ProviderModels.cs`
- Create: `src/AIUsage.Core/Models/DashboardModels.cs`
- Create: `src/AIUsage.Core/Services/ProviderRegistry.cs`
- Create: `src/AIUsage.Core/Services/UsageNormalizer.cs`
- Create: `tests/AIUsage.Tests/AIUsage.Tests.csproj`
- Create: `tests/AIUsage.Tests/ProviderRegistryTests.cs`
- Create: `tests/AIUsage.Tests/UsageNormalizerTests.cs`

- [ ] **Step 1: Write failing provider registry tests**

```csharp
[Fact]
public void DefaultRegistryContainsReadmeProviderSet()
{
    var ids = ProviderRegistry.CreateDefault().Providers.Select(provider => provider.Id).ToArray();

    Assert.Contains("codex", ids);
    Assert.Contains("copilot", ids);
    Assert.Contains("cursor", ids);
    Assert.Contains("antigravity", ids);
    Assert.Contains("kiro", ids);
    Assert.Contains("warp", ids);
    Assert.Contains("gemini", ids);
    Assert.Contains("droid", ids);
    Assert.Contains("claude", ids);
    Assert.Contains("opencode", ids);
    Assert.Contains("kimi", ids);
    Assert.Contains("minimax", ids);
    Assert.Contains("codex-cost", ids);
}
```

- [ ] **Step 2: Write failing usage normalization tests**

```csharp
[Fact]
public void NormalizerAggregatesCostTokensAndLowQuotaAlerts()
{
    var now = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero);
    var snapshots = new[]
    {
        new ProviderUsageSnapshot("codex", "Codex", 0.18, 12.5m, 1000, 2400, now),
        new ProviderUsageSnapshot("claude", "Claude", 0.72, 5.25m, 600, 900, now)
    };

    var overview = UsageNormalizer.BuildDashboard(snapshots, lowQuotaThreshold: 0.2);

    Assert.Equal(2, overview.Cards.Count);
    Assert.Equal(17.75m, overview.TotalCostUsd);
    Assert.Equal(4900, overview.TotalTokens);
    Assert.Single(overview.Alerts);
    Assert.Equal("codex", overview.Alerts[0].ProviderId);
}
```

- [ ] **Step 3: Run tests and confirm they fail because core types are missing**

Run: `dotnet test tests/AIUsage.Tests/AIUsage.Tests.csproj`

Expected: compile failure naming missing `ProviderRegistry`, `ProviderUsageSnapshot`, or `UsageNormalizer`.

- [ ] **Step 4: Implement the core provider and dashboard contracts**

Add immutable records for app sections, provider descriptors, usage snapshots, dashboard cards, alerts, and dashboard overview. Add a default registry with the README provider set. Add a normalizer that orders cards by provider name, totals cost and tokens, and emits low-quota alerts when `RemainingRatio <= lowQuotaThreshold`.

- [ ] **Step 5: Run tests and confirm Task 1 passes**

Run: `dotnet test tests/AIUsage.Tests/AIUsage.Tests.csproj`

Expected: both registry and normalizer tests pass.

## Task 2: Windows Storage And Credentials

**Files:**
- Create: `src/AIUsage.Core/Models/AppSettings.cs`
- Create: `src/AIUsage.Core/Models/CredentialModels.cs`
- Create: `src/AIUsage.Core/Services/WindowsAppPaths.cs`
- Create: `src/AIUsage.Core/Services/JsonSettingsStore.cs`
- Create: `src/AIUsage.Core/Services/DpapiCredentialStore.cs`
- Create: `tests/AIUsage.Tests/WindowsAppPathsTests.cs`
- Create: `tests/AIUsage.Tests/JsonSettingsStoreTests.cs`
- Create: `tests/AIUsage.Tests/DpapiCredentialStoreTests.cs`

- [ ] **Step 1: Write failing path tests**

```csharp
[Fact]
public void PathsUseWindowsAppDataRoots()
{
    var paths = WindowsAppPaths.Create("AIUsage.Tests");

    Assert.EndsWith(Path.Combine("AIUsage.Tests", "settings.json"), paths.SettingsFile, StringComparison.OrdinalIgnoreCase);
    Assert.EndsWith(Path.Combine("AIUsage.Tests", "credentials.json"), paths.CredentialsFile, StringComparison.OrdinalIgnoreCase);
    Assert.Contains("AppData", paths.SettingsDirectory, StringComparison.OrdinalIgnoreCase);
}
```

- [ ] **Step 2: Write failing settings persistence test**

```csharp
[Fact]
public async Task SettingsStoreRoundTripsThemeLanguageAndRefreshInterval()
{
    using var temp = new TemporaryDirectory();
    var store = new JsonSettingsStore(Path.Combine(temp.Path, "settings.json"));
    var settings = AppSettings.Default with { Theme = "dark", Language = "zh", AutoRefreshSeconds = 60 };

    await store.SaveAsync(settings, CancellationToken.None);
    var loaded = await store.LoadAsync(CancellationToken.None);

    Assert.Equal(settings, loaded);
}
```

- [ ] **Step 3: Write failing DPAPI credential test**

```csharp
[Fact]
public async Task CredentialStoreEncryptsPayloadAndRoundTripsForCurrentUser()
{
    using var temp = new TemporaryDirectory();
    var store = new DpapiCredentialStore(Path.Combine(temp.Path, "credentials.json"));
    var credential = new StoredCredential("codex-main", "codex", "primary", BinaryData.FromString("{\"token\":\"secret\"}").ToArray());

    await store.SaveAsync(new[] { credential }, CancellationToken.None);
    var raw = await File.ReadAllTextAsync(Path.Combine(temp.Path, "credentials.json"));
    var loaded = await store.LoadAsync(CancellationToken.None);

    Assert.DoesNotContain("secret", raw, StringComparison.Ordinal);
    Assert.Single(loaded);
    Assert.Equal("{\"token\":\"secret\"}", Encoding.UTF8.GetString(loaded[0].Secret));
}
```

- [ ] **Step 4: Implement paths, JSON settings, and DPAPI credentials**

Use `%AppData%` for settings and credentials, `%LocalAppData%` for logs, profiles, archives, and sidecars. Serialize settings with `System.Text.Json` using indented output. Protect each credential secret separately with `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)`.

- [ ] **Step 5: Run storage tests**

Run: `dotnet test tests/AIUsage.Tests/AIUsage.Tests.csproj --filter "WindowsAppPathsTests|JsonSettingsStoreTests|DpapiCredentialStoreTests"`

Expected: path, settings, and credential tests pass.

## Task 3: Proxy And Runtime Core

**Files:**
- Create: `src/AIUsage.Core/Models/ProxyModels.cs`
- Create: `src/AIUsage.Core/Models/RuntimeModels.cs`
- Create: `src/AIUsage.Core/Services/ManagedConfigBlock.cs`
- Create: `src/AIUsage.Core/Services/RuntimeCommandBuilder.cs`
- Create: `tests/AIUsage.Tests/ManagedConfigBlockTests.cs`
- Create: `tests/AIUsage.Tests/RuntimeCommandBuilderTests.cs`

- [ ] **Step 1: Write failing managed block test**

```csharp
[Fact]
public void ManagedBlockReplaceIsIdempotentAndPreservesUserContent()
{
    const string original = "model = \"gpt-5\"\n# user comment\n";
    var first = ManagedConfigBlock.Replace(original, "aiusage", "port = 4318");
    var second = ManagedConfigBlock.Replace(first, "aiusage", "port = 4318");

    Assert.Contains("model = \"gpt-5\"", second);
    Assert.Contains("# user comment", second);
    Assert.Equal(first, second);
}
```

- [ ] **Step 2: Write failing runtime command test**

```csharp
[Fact]
public void RuntimeCommandBuilderCreatesLoopbackProxyEnvironment()
{
    var command = RuntimeCommandBuilder.ForQuotaServer(
        executablePath: @"C:\AIUsage\QuotaServer.exe",
        target: ProxyTarget.Codex,
        port: 4318,
        upstreamBaseUrl: "https://api.example.com");

    Assert.Equal(@"C:\AIUsage\QuotaServer.exe", command.FileName);
    Assert.Contains(command.Environment, pair => pair.Key == "PROXY_TARGET" && pair.Value == "codex");
    Assert.Contains(command.Environment, pair => pair.Key == "PORT" && pair.Value == "4318");
    Assert.Contains(command.Environment, pair => pair.Key == "UPSTREAM_BASE_URL" && pair.Value == "https://api.example.com");
}
```

- [ ] **Step 3: Implement proxy config and runtime command helpers**

Implement node family enums for Claude, Codex, OpenCode, and CPA. Implement managed config block markers as `# BEGIN AIUsage <name>` and `# END AIUsage <name>`. Implement runtime command records without launching external processes.

- [ ] **Step 4: Run proxy core tests**

Run: `dotnet test tests/AIUsage.Tests/AIUsage.Tests.csproj --filter "ManagedConfigBlockTests|RuntimeCommandBuilderTests"`

Expected: managed block and command builder tests pass.

## Task 4: WinUI Shell

**Files:**
- Create: `src/AIUsage.Windows/AIUsage.Windows.csproj`
- Create: `src/AIUsage.Windows/App.xaml`
- Create: `src/AIUsage.Windows/App.xaml.cs`
- Create: `src/AIUsage.Windows/MainWindow.xaml`
- Create: `src/AIUsage.Windows/MainWindow.xaml.cs`
- Create: `src/AIUsage.Windows/ViewModels/ShellViewModel.cs`
- Create: `src/AIUsage.Windows/ViewModels/DashboardViewModel.cs`
- Create: `src/AIUsage.Windows/Views/DashboardPage.xaml`
- Create: `src/AIUsage.Windows/Views/DashboardPage.xaml.cs`
- Create: `src/AIUsage.Windows/Views/PlaceholderPage.xaml`
- Create: `src/AIUsage.Windows/Views/PlaceholderPage.xaml.cs`

- [ ] **Step 1: Write view-model tests before XAML**

Add tests that construct `ShellViewModel` and assert it exposes all expected navigation items, defaults to Dashboard, and can select Codex without throwing.

- [ ] **Step 2: Implement shell view models**

Use CommunityToolkit.Mvvm `ObservableObject`. Bind navigation items to core `AppSection` values. Dashboard view model uses `UsageNormalizer` with sample data until live adapters are translated.

- [ ] **Step 3: Implement WinUI XAML shell**

Use `NavigationView` with pane display mode left, grouped proxy entries, and content frame. Avoid marketing copy. Keep page sections compact and task-focused.

- [ ] **Step 4: Build the WinUI project**

Run: `dotnet build src/AIUsage.Windows/AIUsage.Windows.csproj`

Expected: build succeeds on a machine with .NET SDK and WinUI build support. If the local machine lacks Visual Studio desktop workloads, capture the exact missing-workload error in `docs/WINDOWS_PORT.md`.

## Task 5: Windows Documentation And GitHub Metadata

**Files:**
- Create: `docs/WINDOWS_PORT.md`
- Modify: `.gitignore`
- Modify: `README.zh-CN.md`
- Modify: `README.md`
- Create: `.github/workflows/windows.yml`

- [ ] **Step 1: Add Windows build documentation**

Document prerequisites: Windows 11, .NET 10 SDK pinned by `global.json`, Visual Studio 2022 17.x or newer, or matching Build Tools with .NET desktop development plus WinUI / Windows App SDK components, and Windows App SDK 2.3.1 restore through NuGet. Include commands for `dotnet restore`, core tests, and WinUI build.

- [ ] **Step 2: Add README status section**

Add a short Windows port note that points to `docs/WINDOWS_PORT.md` and explains that macOS releases remain unchanged while the fork branch contains the WinUI port foundation.

- [ ] **Step 3: Add workflow**

Add a Windows CI workflow that restores the solution, runs core tests, and builds the WinUI project on `windows-latest`.

- [ ] **Step 4: Verify docs contain no stale macOS-only install claim for Windows**

Run: `rg "Windows|WinUI|macOS" README.md README.zh-CN.md docs/WINDOWS_PORT.md`

Expected: Windows notes point to the new doc and macOS installation remains labeled macOS.

## Task 6: Verification, Commit, And Push

**Files:**
- All files changed by Tasks 1-5.

- [ ] **Step 1: Run full available verification**

Run:

```powershell
dotnet --info
dotnet test tests/AIUsage.Tests/AIUsage.Tests.csproj
dotnet build src/AIUsage.Windows/AIUsage.Windows.csproj
git status --short
```

Expected: core tests pass. WinUI build either passes or documents missing local workload with exact error.

- [ ] **Step 2: Review diff**

Run: `git diff --stat` and inspect new project files for generated noise, secrets, absolute temp paths, or binary artifacts.

- [ ] **Step 3: Commit**

Run:

```powershell
git add .
git commit -m "feat: add Windows WinUI port foundation"
```

- [ ] **Step 4: Push**

Run:

```powershell
git push -u origin codex/windows-winui-port
```

Expected: branch is available on `gao918929/AIUsage-windows`.

## Self-Review

- Spec coverage: The tasks cover Windows solution structure, core contracts, storage, credentials, proxy runtime contracts, WinUI shell, docs, CI, verification, commit, and push.
- Placeholder scan: The plan contains concrete paths, test examples, commands, and expected outcomes.
- Type consistency: Types referenced in tests are introduced in the same or earlier tasks.
