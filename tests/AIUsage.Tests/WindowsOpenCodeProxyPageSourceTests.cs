namespace AIUsage.Tests;

public sealed class WindowsOpenCodeProxyPageSourceTests
{
    [Fact]
    public async Task OpenCodeProxyPagePersistsNodesUnderSettingsDirectory()
    {
        var source = await ReadOpenCodeProxyPageSourceAsync();

        Assert.Contains("OpenCodeNodeStoreFileName = \"aiusage-opencode-nodes.json\"", source);
        Assert.Contains("Path.Combine(settingsDirectory, OpenCodeNodeStoreFileName)", source);
        Assert.Contains("LoadOpenCodeNodeStore()", source);
        Assert.Contains("SaveOpenCodeNodeStore()", source);
        Assert.Contains("本机未发现节点配置，已提供模板", source);
        Assert.Contains("CreateTemplateNodes", source);
    }

    [Fact]
    public async Task OpenCodeProxyPageDoesNotShipProductionUsageOrRequestSeeds()
    {
        var source = await ReadOpenCodeProxyPageSourceAsync();
        var blockedFragments = new[]
        {
            "CreateSeedNodes",
            "SeedRecentRequests",
            "OpenCode 全局生产节点",
            "生产默认节点",
            "1284",
            "18.42",
            "921_000",
            "332_000",
            "184_000",
            "12 分钟前",
            "36 分钟前",
            "今天 10:18",
            "AddUsageSample",
            "Random.Shared",
            "MarkLatency(Random"
        };

        foreach (var fragment in blockedFragments)
        {
            Assert.DoesNotContain(fragment, source);
        }
    }

    [Fact]
    public async Task OpenCodeProxyPageRefreshLatencyUsesARealNetworkProbe()
    {
        var source = await ReadOpenCodeProxyPageSourceAsync();

        Assert.Contains("using System.Diagnostics;", source);
        Assert.Contains("using System.Net.Http;", source);
        Assert.Contains("HttpClient", source);
        Assert.Contains("Stopwatch.StartNew()", source);
        Assert.Contains("SetLatency(true", source);
        Assert.DoesNotContain("private void RefreshNodeLatency(OpenCodeNodeCardModel node)\r\n    {\r\n        node.MarkLatencyUnavailable();", source);
    }

    [Fact]
    public async Task OpenCodeProxyPageProxyOnlyCopiesCommandInsteadOfClaimingStarted()
    {
        var source = await ReadOpenCodeProxyPageSourceAsync();

        Assert.Contains("BuildProxyOnlyRuntimeCommandText", source);
        Assert.Contains("CopyToClipboard(BuildProxyOnlyRuntimeCommandText(node))", source);
        Assert.Contains("已复制", source);
        Assert.Contains("已准备", source);
        Assert.DoesNotContain("已仅启动本机代理", source);
        Assert.DoesNotContain("已启动本机代理", source);
    }

    [Fact]
    public async Task OpenCodeProxyPageDoesNotShipFixedSharedClientSecrets()
    {
        var source = await ReadOpenCodeProxyPageSourceAsync();

        Assert.DoesNotContain("opencode-client-key", source);
        Assert.DoesNotContain("sk-opencode-local", source);
        Assert.Contains("AIUSAGE_OPENCODE_API_KEY", source);
        Assert.Contains("本机生成", source);
    }

    [Fact]
    public async Task OpenCodeProxyPageShowsChineseTokenLabels()
    {
        var source = await ReadOpenCodeProxyPageSourceAsync();
        var xaml = await ReadOpenCodeProxyPageXamlAsync();

        Assert.DoesNotContain("Text=\"Tokens\"", xaml);
        Assert.DoesNotContain("OpenCodeOverviewStat.Create(\"Tokens\"", source);
        Assert.DoesNotContain("输入 Tokens", source);
        Assert.DoesNotContain("输出 Tokens", source);
        Assert.Contains("Text=\"令牌\"", xaml);
        Assert.Contains("OpenCodeOverviewStat.Create(\"令牌\"", source);
        Assert.Contains("输入令牌", source);
        Assert.Contains("输出令牌", source);
    }

    private static async Task<string> ReadOpenCodeProxyPageSourceAsync()
    {
        var repoRoot = FindRepositoryRoot();
        return await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "OpenCodeProxyPage.xaml.cs"));
    }

    private static async Task<string> ReadOpenCodeProxyPageXamlAsync()
    {
        var repoRoot = FindRepositoryRoot();
        return await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "OpenCodeProxyPage.xaml"));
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
