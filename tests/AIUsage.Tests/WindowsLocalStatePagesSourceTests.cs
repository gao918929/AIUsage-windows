namespace AIUsage.Tests;

public sealed class WindowsLocalStatePagesSourceTests
{
    [Fact]
    public async Task MigrationPagesUseLocalStateSourcesInsteadOfSampleFactories()
    {
        var sources = await ReadMigrationPageSourcesAsync();
        var combined = string.Join('\n', sources.Select(source => source.CodeBehind));

        Assert.Contains("WindowsAppPaths.Create()", combined);
        Assert.Contains("WindowsFeatureScanner", combined);
        Assert.Contains("UsageArchiveDirectory", combined);
        Assert.Contains("LogsDirectory", combined);
        Assert.Contains("ProviderRegistry.CreateDefault()", combined);

        var blockedFragments = new[]
        {
            "CreateSampleProviders",
            "CreateSampleRecords",
            "CreateLocalEvents",
            "CreateSampleAlerts",
            "CreateSampleResetAccounts",
            "team@aiusage.local",
            "claude.pro@aiusage.local",
            "api.example.com"
        };

        foreach (var fragment in blockedFragments)
        {
            Assert.DoesNotContain(fragment, combined);
        }
    }

    [Fact]
    public async Task MigrationPagesKeepOrdinaryUiCopyLocalized()
    {
        var sources = await ReadMigrationPageSourcesAsync();
        var combined = string.Join('\n', sources.Select(source => source.Xaml + "\n" + source.CodeBehind));

        var blockedLabels = new[]
        {
            "New API Provider",
            "Text=\"Track\"",
            "Text=\"Tokens\""
        };

        foreach (var label in blockedLabels)
        {
            Assert.DoesNotContain(label, combined);
        }

        Assert.Contains("新增 API 提供商", combined);
        Assert.Contains("轨道", combined);
        Assert.Contains("本机未发现数据", combined);
        Assert.Contains("扫描日志目录", combined);
    }

    [Fact]
    public async Task LocalStatePagesDoNotUseLightBrushTokensInDarkShell()
    {
        var sources = await ReadMigrationPageSourcesAsync();
        var combined = string.Join('\n', sources.Select(source => source.CodeBehind));

        var blockedLightTokens = new[]
        {
            "PrimaryText { get; } = Create(42, 45, 51)",
            "PrimaryText { get; } = Create(38, 42, 48)",
            "NeutralBackground { get; } = Create(244, 246, 250",
            "NeutralBackground { get; } = Create(246, 247, 250",
            "NeutralBorder { get; } = Create(205, 211, 220",
            "NeutralBorder { get; } = Create(206, 212, 222"
        };

        foreach (var token in blockedLightTokens)
        {
            Assert.DoesNotContain(token, combined);
        }
    }

    private static async Task<IReadOnlyList<PageSource>> ReadMigrationPageSourcesAsync()
    {
        var repoRoot = FindRepositoryRoot();
        var viewsDirectory = Path.Combine(repoRoot, "src", "AIUsage.Windows", "Views");
        var pageNames = new[]
        {
            "ApiProvidersPage",
            "UsageStatsPage",
            "CallAnalyticsPage",
            "InboxPage"
        };

        var sources = new List<PageSource>();
        foreach (var pageName in pageNames)
        {
            var xamlPath = Path.Combine(viewsDirectory, $"{pageName}.xaml");
            var codeBehindPath = xamlPath + ".cs";

            Assert.True(File.Exists(xamlPath), $"缺少页面 XAML：{xamlPath}");
            Assert.True(File.Exists(codeBehindPath), $"缺少页面代码：{codeBehindPath}");

            sources.Add(new PageSource(
                pageName,
                await File.ReadAllTextAsync(xamlPath),
                await File.ReadAllTextAsync(codeBehindPath)));
        }

        return sources;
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

    private sealed record PageSource(string Name, string Xaml, string CodeBehind);
}
