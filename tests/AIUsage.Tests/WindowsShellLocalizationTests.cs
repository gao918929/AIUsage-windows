namespace AIUsage.Tests;

public sealed class WindowsShellLocalizationTests
{
    [Fact]
    public async Task ShellUsesChineseNavigationTitlesAndSettingsRoute()
    {
        var repoRoot = FindRepositoryRoot();
        var appSectionSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Core",
            "Models",
            "AppSection.cs"));
        var shellSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "ShellViewModel.cs"));
        var scannerSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Core",
            "Services",
            "WindowsFeatureScanner.cs"));
        var mainWindowSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "MainWindow.xaml.cs"));
        var traySource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Services",
            "TrayIconService.cs"));

        var expectedNavigationTitles = new[]
        {
            "仪表盘",
            "订阅账号",
            "CPA 网关",
            "API 提供商",
            "Claude",
            "Codex",
            "OpenCode",
            "用量统计",
            "调用分析",
            "消息",
            "设置"
        };

        foreach (var title in expectedNavigationTitles)
        {
            Assert.Contains(title, appSectionSource);
            Assert.Contains(title, scannerSource);
        }

        var shellText = string.Join(Environment.NewLine, appSectionSource, scannerSource, shellSource, traySource);
        Assert.DoesNotContain("\"总览\"", shellText);
        Assert.DoesNotContain("代理管理", shellText);
        Assert.DoesNotContain("Claude 管理", shellText);
        Assert.DoesNotContain("Codex 管理", shellText);
        Assert.DoesNotContain("OpenCode 管理", shellText);
        Assert.DoesNotContain("收件箱", shellText);
        Assert.Contains("代理", shellSource);
        Assert.Contains("WindowsFeatureScanner.TitleFor", shellSource);
        Assert.Contains("AppSectionId.Settings => typeof(SettingsPage)", mainWindowSource);
        Assert.Contains("显示主窗口", traySource);
        Assert.Contains("仪表盘", traySource);
        Assert.Contains("退出", traySource);
    }

    [Fact]
    public async Task ShellRoutesOriginalSectionsToDedicatedWindowsPages()
    {
        var repoRoot = FindRepositoryRoot();
        var mainWindowSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "MainWindow.xaml.cs"));

        var expectedRoutes = new[]
        {
            "AppSectionId.Subscriptions => typeof(SubscriptionsPage)",
            "AppSectionId.CpaGateway => typeof(CpaGatewayPage)",
            "AppSectionId.ApiProviders => typeof(ApiProvidersPage)",
            "AppSectionId.Claude => typeof(ClaudeHubPage)",
            "AppSectionId.Codex => typeof(CodexProxyPage)",
            "AppSectionId.OpenCode => typeof(OpenCodeProxyPage)",
            "AppSectionId.UsageStats => typeof(UsageStatsPage)",
            "AppSectionId.CallAnalytics => typeof(CallAnalyticsPage)",
            "AppSectionId.Inbox => typeof(InboxPage)"
        };

        foreach (var route in expectedRoutes)
        {
            Assert.Contains(route, mainWindowSource);
        }

        Assert.DoesNotContain("_ => typeof(FeaturePage)", mainWindowSource);
    }

    [Fact]
    public async Task ShellUsesFaithfulLightNavigationChrome()
    {
        var repoRoot = FindRepositoryRoot();
        var appSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "App.xaml"));
        var mainWindowXaml = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "MainWindow.xaml"));
        var mainWindowSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "MainWindow.xaml.cs"));

        Assert.Contains("RequestedTheme=\"Light\"", appSource);
        Assert.Contains("Color=\"#FFF6F5F3\"", appSource);
        Assert.Contains("Color=\"#FFFEFDFB\"", appSource);
        Assert.Contains("Color=\"#1A000000\"", appSource);
        Assert.DoesNotContain("RequestedTheme=\"Dark\"", appSource);
        Assert.DoesNotContain("#FF171717", appSource);
        Assert.DoesNotContain("#FF131716", appSource);
        Assert.Contains("AIUsageWindowBackgroundBrush", appSource);
        Assert.Contains("AIUsagePaneBackgroundBrush", appSource);
        Assert.Contains("AIUsageSurfaceBrush", appSource);
        Assert.Contains("AIUsageStrokeBrush", appSource);
        Assert.Contains("AIUsageNavBlueBrush", appSource);
        Assert.Contains("AIUsageNavTealBrush", appSource);
        Assert.Contains("AIUsageNavOrangeBrush", appSource);
        Assert.Contains("RequestedTheme=\"Light\"", mainWindowXaml);
        Assert.Contains("NavigationViewDefaultPaneBackground", mainWindowXaml);
        Assert.Contains("{StaticResource AIUsagePaneBackgroundBrush}", mainWindowXaml);
        Assert.DoesNotContain("Color=\"#FFF2F2F4\"", mainWindowXaml);
        Assert.DoesNotContain("RequestedTheme=\"Dark\"", mainWindowXaml);
        Assert.DoesNotContain("#FF131716", mainWindowXaml);
        Assert.Contains("NavigationViewItemHeader", mainWindowSource);
        Assert.Contains("Content = \"代理\"", mainWindowSource);
        Assert.Contains("NavigationViewItemSeparator", mainWindowSource);
    }

    [Fact]
    public async Task HighDensityWindowsPagesUseLightLocalBrushes()
    {
        var repoRoot = FindRepositoryRoot();
        var relativePaths = new[]
        {
            Path.Combine("src", "AIUsage.Windows", "Views", "SubscriptionsPage.xaml.cs"),
            Path.Combine("src", "AIUsage.Windows", "Views", "UsageStatsPage.xaml.cs"),
            Path.Combine("src", "AIUsage.Windows", "Views", "CallAnalyticsPage.xaml.cs"),
            Path.Combine("src", "AIUsage.Windows", "Views", "InboxPage.xaml.cs")
        };

        foreach (var relativePath in relativePaths)
        {
            var source = await File.ReadAllTextAsync(Path.Combine(repoRoot, relativePath));

            Assert.Contains("PrimaryText { get; } = Create(31, 28, 26)", source);
            Assert.Contains("NeutralBackground { get; } = Create(254, 253, 251, 0.96)", source);
            Assert.Contains("NeutralBorder { get; } = Create(31, 28, 26, 0.12)", source);
            Assert.DoesNotContain("Create(28, 30, 35)", source);
            Assert.DoesNotContain("Create(255, 255, 255, 0.92)", source);
            Assert.DoesNotContain("Create(222, 225, 232", source);
            Assert.DoesNotContain("Create(235, 239, 245)", source);
            Assert.DoesNotContain("Create(31, 35, 35", source);
            Assert.DoesNotContain("Create(73, 82, 82", source);
        }
    }

    [Fact]
    public async Task FeaturePageUsesChineseFriendlyScanTimeFormat()
    {
        var repoRoot = FindRepositoryRoot();
        var featurePageViewModelSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "FeaturePageViewModel.cs"));

        Assert.Contains("yyyy-MM-dd HH:mm", featurePageViewModelSource);
        Assert.DoesNotContain(":g}", featurePageViewModelSource);
    }

    [Fact]
    public async Task DashboardUsesOriginalOverviewSectionsInsteadOfSampleShell()
    {
        var repoRoot = FindRepositoryRoot();
        var dashboardPageSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "DashboardPage.xaml"));
        var dashboardViewModelSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "DashboardViewModel.cs"));

        Assert.Contains("今日令牌", dashboardPageSource);
        Assert.Contains("26 周活动热力图", dashboardPageSource);
        Assert.Contains("需要关注", dashboardPageSource);
        Assert.Contains("管理全部账号", dashboardPageSource);
        Assert.Contains("AIUsageWindowBackgroundBrush", dashboardPageSource);
        Assert.Contains("AIUsageSurfaceBrush", dashboardPageSource);
        Assert.Contains("OpenSubscriptionsButton_Click", dashboardPageSource);
        Assert.Contains("OpenAccountDetailsButton_Click", dashboardPageSource);
        Assert.Contains("WindowsAppPaths.Create()", dashboardViewModelSource);
        Assert.Contains("ProviderRegistry.CreateDefault()", dashboardViewModelSource);
        Assert.Contains("UsageArchiveDirectory", dashboardViewModelSource);
        Assert.Contains("LogsDirectory", dashboardViewModelSource);
        Assert.Contains("DashboardProviderVisual.EmptySources", dashboardViewModelSource);
        Assert.Contains("Claude Code", dashboardViewModelSource);
        Assert.Contains("Codex", dashboardViewModelSource);
        Assert.Contains("OpenCode", dashboardViewModelSource);
        Assert.Contains("本机未发现数据", dashboardViewModelSource);
        Assert.Contains("扫描日志目录", dashboardViewModelSource);
        Assert.DoesNotContain("Width=\"{Binding ViewportWidth", dashboardPageSource);
        Assert.DoesNotContain("Width=\"340\"", dashboardPageSource);
        Assert.DoesNotContain("Manage all accounts", dashboardPageSource);
        Assert.DoesNotContain("用量示例", dashboardPageSource);
        Assert.DoesNotContain("示例用量", dashboardViewModelSource);
        Assert.DoesNotContain("44,210", dashboardViewModelSource);
        Assert.DoesNotContain("1,284,600", dashboardViewModelSource);
        Assert.DoesNotContain("$13.41", dashboardViewModelSource);
        Assert.DoesNotContain("$286.72", dashboardViewModelSource);
        Assert.DoesNotContain("claude-pro-team", dashboardViewModelSource);
        Assert.DoesNotContain("gateway-default", dashboardViewModelSource);
        Assert.DoesNotContain("18,420 令牌", dashboardViewModelSource);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "src", "AIUsage.Windows")) &&
                File.Exists(Path.Combine(current.FullName, "AIUsage.Windows.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("未找到 AIUsage Windows 仓库根目录。");
    }
}
