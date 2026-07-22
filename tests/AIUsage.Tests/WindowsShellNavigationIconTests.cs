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
            ("AppSectionId.CpaGateway", "\\uE968", "Network is closer to the CPA gateway brand entry than a page icon"),
            ("AppSectionId.ApiProviders", "\\uE7B8", "Package mirrors the shipping box provider catalog cue"),
            ("AppSectionId.Codex", "\\uE943", "Code keeps Codex close to its brand role"),
            ("AppSectionId.Claude", "\\uE753", "Cloud is the closest built-in Claude brand cue available in the shell"),
            ("AppSectionId.OpenCode", "\\uEC7A", "DeveloperTools keeps OpenCode distinct from generic web/globe navigation"),
            ("AppSectionId.UsageStats", "\\uE9D2", "AreaChart mirrors usage charting"),
            ("AppSectionId.CallAnalytics", "\\uE950", "Component is closer to puzzlepiece.extension than diagnostics"),
            ("AppSectionId.Inbox", "\\uE7E7", "ActionCenterNotification mirrors bell.fill"),
            ("AppSectionId.Settings", "\\uE713", "Setting mirrors gearshape")
        };
        var missingWindowsGlyphs = expectedWindowsGlyphs
            .Where(item => !shellSource.Contains($"{item.Item1} => \"{item.Item2}\"", StringComparison.Ordinal))
            .Select(item => $"{item.Item1} should use {item.Item2}: {item.Item3}")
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
            .Concat(staleGlyphsStillUsed)
            .ToArray();

        Assert.True(failures.Length == 0, string.Join(Environment.NewLine, failures));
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
