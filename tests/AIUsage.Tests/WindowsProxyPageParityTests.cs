namespace AIUsage.Tests;

public sealed class WindowsProxyPageParityTests
{
    [Fact]
    public async Task ProxyPagesUseCoreRuntimePathsAndManagedConfigBlocks()
    {
        var sources = await ReadProxyPageSourcesAsync();

        foreach (var source in sources)
        {
            Assert.Contains("WindowsAppPaths.Create()", source.CodeBehind);
            Assert.Contains("RuntimeCommandBuilder.ForQuotaServer", source.CodeBehind);
            Assert.Contains("ManagedConfigBlock.ApplyWithBackupAsync", source.CodeBehind);
            Assert.Contains("ManagedConfigBlock.RestoreFromBackupAsync", source.CodeBehind);
        }

        Assert.Contains("settings.json", sources.Single(source => source.Name == "ClaudeHubPage").CodeBehind);
        Assert.Contains("config.toml", sources.Single(source => source.Name == "CodexProxyPage").CodeBehind);
        Assert.Contains("opencode.json", sources.Single(source => source.Name == "OpenCodeProxyPage").CodeBehind);
    }

    [Fact]
    public async Task ProxyPagesDoNotKeepUnlocalizedOrdinaryLabels()
    {
        var sources = await ReadProxyPageSourcesAsync();
        var blockedLabels = new[]
        {
            "Global Proxy",
            "Add Node",
            "Open Claude",
            "Open in Browser",
            "Active",
            "Idle",
            "Running",
            "Stopped",
            "Not connected",
            "One node library",
            "Claude Desktop Gateway",
            "Codex 代理管理",
            "OpenCode 代理管理"
        };

        foreach (var source in sources)
        {
            var combined = source.Xaml + Environment.NewLine + source.CodeBehind;
            foreach (var label in blockedLabels)
            {
                Assert.DoesNotContain(label, combined);
            }
        }
    }

    [Fact]
    public async Task CodexProxyPagePersistsNodesUnderSettingsDirectory()
    {
        var codexSource = (await ReadProxyPageSourcesAsync())
            .Single(source => source.Name == "CodexProxyPage")
            .CodeBehind;

        Assert.Contains("aiusage-codex-nodes.json", codexSource);
        Assert.Contains("Path.Combine(settingsDirectory, CodexNodeStoreFileName)", codexSource);
        Assert.Contains("本机未发现节点配置，已提供模板", codexSource);
        Assert.Contains("LoadCodexNodeStore()", codexSource);
        Assert.Contains("SaveCodexNodeStore()", codexSource);
    }

    [Fact]
    public async Task CodexProxyPageDoesNotShipProductionUsageOrHealthSeeds()
    {
        var codexSource = (await ReadProxyPageSourcesAsync())
            .Single(source => source.Name == "CodexProxyPage")
            .CodeBehind;

        Assert.DoesNotContain("CreateSeedNodes", codexSource);
        Assert.DoesNotContain("1284", codexSource);
        Assert.DoesNotContain("18.42", codexSource);
        Assert.DoesNotContain("642_800", codexSource);
        Assert.DoesNotContain("OpenAI 官方 Responses · 200 · 148ms", codexSource);
        Assert.DoesNotContain("HealthText = \"200 ·", codexSource);
        Assert.Contains("CreateTemplateNodes", codexSource);
    }

    private static async Task<IReadOnlyList<ProxyPageSource>> ReadProxyPageSourcesAsync()
    {
        var repoRoot = FindRepositoryRoot();
        var viewsDirectory = Path.Combine(repoRoot, "src", "AIUsage.Windows", "Views");
        var pageNames = new[]
        {
            "ClaudeHubPage",
            "CodexProxyPage",
            "OpenCodeProxyPage"
        };

        var sources = new List<ProxyPageSource>();
        foreach (var pageName in pageNames)
        {
            sources.Add(new ProxyPageSource(
                pageName,
                await File.ReadAllTextAsync(Path.Combine(viewsDirectory, $"{pageName}.xaml")),
                await File.ReadAllTextAsync(Path.Combine(viewsDirectory, $"{pageName}.xaml.cs"))));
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

    private sealed record ProxyPageSource(string Name, string Xaml, string CodeBehind);
}
