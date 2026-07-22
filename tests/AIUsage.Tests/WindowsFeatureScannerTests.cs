using AIUsage.Core.Models;
using AIUsage.Core.Services;

namespace AIUsage.Tests;

public sealed class WindowsFeatureScannerTests
{
    [Fact]
    public void ScannerProvidesChineseTitlesForWindowsSections()
    {
        using var appDataRoot = new TemporaryDirectory();
        using var localAppDataRoot = new TemporaryDirectory();
        using var userProfileRoot = new TemporaryDirectory();
        var paths = WindowsAppPaths.Create(
            "AIUsage.Tests",
            appDataRoot.Path,
            localAppDataRoot.Path,
            userProfileRoot.Path);

        var scanner = new WindowsFeatureScanner(paths);

        Assert.Equal("仪表盘", scanner.Scan(AppSectionId.Dashboard).Title);
        Assert.Equal("CPA 网关", scanner.Scan(AppSectionId.CpaGateway).Title);
        Assert.Equal("API 提供商", scanner.Scan(AppSectionId.ApiProviders).Title);
        Assert.Equal("Claude", scanner.Scan(AppSectionId.Claude).Title);
        Assert.Equal("Codex", scanner.Scan(AppSectionId.Codex).Title);
        Assert.Equal("OpenCode", scanner.Scan(AppSectionId.OpenCode).Title);
        Assert.Equal("消息", scanner.Scan(AppSectionId.Inbox).Title);
        Assert.Equal("设置", scanner.Scan(AppSectionId.Settings).Title);
    }

    [Fact]
    public void ScannerReportsExistingCodexAndClaudeDirectories()
    {
        using var appDataRoot = new TemporaryDirectory();
        using var localAppDataRoot = new TemporaryDirectory();
        using var userProfileRoot = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(userProfileRoot.Path, ".codex"));
        Directory.CreateDirectory(Path.Combine(userProfileRoot.Path, ".claude"));
        var paths = WindowsAppPaths.Create(
            "AIUsage.Tests",
            appDataRoot.Path,
            localAppDataRoot.Path,
            userProfileRoot.Path);

        var scanner = new WindowsFeatureScanner(paths);

        var codex = scanner.Scan(AppSectionId.Codex);
        var claude = scanner.Scan(AppSectionId.Claude);

        Assert.True(codex.IsReady);
        Assert.True(claude.IsReady);
        Assert.Contains(codex.PathChecks, item => item.Label == "Codex 配置目录" && item.Exists);
        Assert.Contains(claude.PathChecks, item => item.Label == "Claude 配置目录" && item.Exists);
    }

    [Fact]
    public void ScannerExposesSettingsPersistenceTargets()
    {
        using var appDataRoot = new TemporaryDirectory();
        using var localAppDataRoot = new TemporaryDirectory();
        using var userProfileRoot = new TemporaryDirectory();
        var paths = WindowsAppPaths.Create(
            "AIUsage.Tests",
            appDataRoot.Path,
            localAppDataRoot.Path,
            userProfileRoot.Path);

        var scanner = new WindowsFeatureScanner(paths);

        var settings = scanner.Scan(AppSectionId.Settings);

        Assert.Equal("设置", settings.Title);
        Assert.Contains(settings.PathChecks, item => item.Label == "设置文件" && item.Path == paths.SettingsFile);
        Assert.Contains(settings.Actions, action => action.Label == "保存偏好设置");
    }
}
