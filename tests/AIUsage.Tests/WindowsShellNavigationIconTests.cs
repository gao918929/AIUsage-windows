namespace AIUsage.Tests;

public sealed class WindowsShellNavigationIconTests
{
    [Fact]
    public async Task ShellNavigationIconsMirrorMacSidebarIntent()
    {
        var repoRoot = FindRepositoryRoot();
        var macSidebarSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "AIUsage",
            "Views",
            "SidebarNavigation.swift"));
        var shellSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "ShellViewModel.cs"));

        var macReferenceIcons = new[]
        {
            "icon: .system(\"chart.bar.doc.horizontal\")",
            "icon: .system(\"person.2.crop.square.stack.fill\")",
            "icon: .providerAsset(\"cliproxyapi\")",
            "icon: .system(\"shippingbox.fill\")",
            "icon: .providerAsset(\"codex\")",
            "icon: .providerAsset(\"claude\")",
            "icon: .providerAsset(\"opencode\")",
            "icon: .system(\"chart.bar.xaxis\")",
            "icon: .system(\"puzzlepiece.extension\")",
            "icon: .system(\"bell.fill\")",
            "icon: .system(\"gearshape\")"
        };
        var missingMacReferences = macReferenceIcons
            .Where(reference => !macSidebarSource.Contains(reference, StringComparison.Ordinal))
            .ToArray();

        var expectedWindowsGlyphs = new[]
        {
            ("AppSectionId.Dashboard", "\\uE9F9", "ReportDocument keeps the chart-and-document dashboard cue"),
            ("AppSectionId.Subscriptions", "\\uE716", "People keeps the multi-account cue"),
            ("AppSectionId.ApiProviders", "\\uE7B8", "Package mirrors the shipping box provider catalog cue"),
            ("AppSectionId.UsageStats", "\\uE9D2", "AreaChart mirrors usage charting"),
            ("AppSectionId.CallAnalytics", "\\uE950", "Component is closer to puzzlepiece.extension than diagnostics"),
            ("AppSectionId.Inbox", "\\uE7E7", "ActionCenterNotification mirrors bell.fill"),
            ("AppSectionId.Settings", "\\uE713", "Setting mirrors gearshape")
        };
        var missingWindowsGlyphs = expectedWindowsGlyphs
            .Where(item => !shellSource.Contains($"{item.Item1} => \"{item.Item2}\"", StringComparison.Ordinal))
            .Select(item => $"{item.Item1} should use {item.Item2}: {item.Item3}")
            .ToArray();

        var expectedProviderAssets = new[]
        {
            ("AppSectionId.CpaGateway", "cliproxyapi.svg"),
            ("AppSectionId.Codex", "codex.png"),
            ("AppSectionId.Claude", "claude.svg"),
            ("AppSectionId.OpenCode", "opencode.svg")
        };
        var missingProviderAssets = expectedProviderAssets
            .Where(item => !shellSource.Contains($"{item.Item1} => \"{item.Item2}\"", StringComparison.Ordinal))
            .Select(item => $"{item.Item1} should use original provider asset {item.Item2}")
            .ToArray();

        var expectedTintBrushes = new[]
        {
            ("AppSectionId.Dashboard", "AIUsageNavBlueBrush"),
            ("AppSectionId.Subscriptions", "AIUsageNavIndigoBrush"),
            ("AppSectionId.CpaGateway", "AIUsageNavPurpleBrush"),
            ("AppSectionId.ApiProviders", "AIUsageNavTealBrush"),
            ("AppSectionId.Codex", "AIUsageNavPrimaryBrush"),
            ("AppSectionId.Claude", "AIUsageNavPrimaryBrush"),
            ("AppSectionId.OpenCode", "AIUsageNavPrimaryBrush"),
            ("AppSectionId.UsageStats", "AIUsageNavGreenBrush"),
            ("AppSectionId.CallAnalytics", "AIUsageNavPurpleBrush"),
            ("AppSectionId.Inbox", "AIUsageNavOrangeBrush"),
            ("AppSectionId.Settings", "AIUsageNavGrayBrush")
        };
        var missingTintBrushes = expectedTintBrushes
            .Where(item => !shellSource.Contains($"{item.Item1} => \"{item.Item2}\"", StringComparison.Ordinal))
            .Select(item => $"{item.Item1} should use original macOS sidebar tint {item.Item2}")
            .ToArray();

        var staleWindowsGlyphs = new[]
        {
            ("AppSectionId.Dashboard", "\\uE80F", "Home"),
            ("AppSectionId.Subscriptions", "\\uE77B", "Contact"),
            ("AppSectionId.CpaGateway", "\\uE7C3", "Page"),
            ("AppSectionId.ApiProviders", "\\uE8AC", "Rename"),
            ("AppSectionId.OpenCode", "\\uE774", "Globe"),
            ("AppSectionId.CallAnalytics", "\\uE9D9", "Diagnostic"),
            ("AppSectionId.Inbox", "\\uE715", "Mail")
        };
        var staleGlyphsStillUsed = staleWindowsGlyphs
            .Where(item => shellSource.Contains($"{item.Item1} => \"{item.Item2}\"", StringComparison.Ordinal))
            .Select(item => $"{item.Item1} still uses {item.Item2} ({item.Item3})")
            .ToArray();

        var failures = missingMacReferences
            .Select(reference => $"macOS reference missing: {reference}")
            .Concat(missingWindowsGlyphs)
            .Concat(missingProviderAssets)
            .Concat(missingTintBrushes)
            .Concat(staleGlyphsStillUsed)
            .ToArray();

        Assert.True(failures.Length == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task ShellRendersProviderAssetsWithImageIcons()
    {
        var repoRoot = FindRepositoryRoot();
        var mainWindowSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "MainWindow.xaml.cs"));
        var navigationItemSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "NavigationItemViewModel.cs"));
        var shellSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "ShellViewModel.cs"));
        var projectSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "AIUsage.Windows.csproj"));

        var expectedAssets = new[]
        {
            "cliproxyapi.svg",
            "codex.png",
            "claude.svg",
            "opencode.svg"
        };

        Assert.Contains("IconAssetPath", navigationItemSource);
        Assert.Contains("TintBrushKey", navigationItemSource);
        Assert.Contains("ImageIcon", mainWindowSource);
        Assert.Contains("SvgImageSource", mainWindowSource);
        Assert.Contains("BitmapImage", mainWindowSource);
        Assert.Contains("ms-appx:///Assets/ProviderIcons/", mainWindowSource);
        Assert.Contains("ResolveIconTintBrush(item.TintBrushKey)", mainWindowSource);
        Assert.Contains("Foreground = ResolveIconTintBrush(item.TintBrushKey)", mainWindowSource);
        Assert.Contains("Assets\\ProviderIcons\\**\\*.*", projectSource);
        Assert.Contains("CopyProviderIconAssetsToPublishDirectory", projectSource);

        foreach (var asset in expectedAssets)
        {
            Assert.True(
                File.Exists(Path.Combine(repoRoot, "src", "AIUsage.Windows", "Assets", "ProviderIcons", asset)),
                $"Windows provider asset missing: {asset}");
            Assert.Contains(asset, shellSource + "\n" + mainWindowSource + "\n" + projectSource);
        }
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
