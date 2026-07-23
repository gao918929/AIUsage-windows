namespace AIUsage.Tests;

public class SubscriptionsPageSourceTests
{
    [Fact]
    public async Task SubscriptionsPageUsesChineseLightSourcePickerCopy()
    {
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        var expectedCopy = new[]
        {
            "选择要扫描的来源",
            "只有勾选的应用和来源会在刷新时被扫描。",
            "官方服务",
            "本地 Token 统计",
            "搜索应用",
            "全选",
            "清空",
            "添加所选",
            "已选",
            "显示",
            "没有匹配的应用",
            "请选择要扫描的来源"
        };

        foreach (var text in expectedCopy)
        {
            Assert.Contains(text, combined);
        }

        Assert.DoesNotContain("Add App", combined);
        Assert.DoesNotContain("Page Batch", combined);
        Assert.DoesNotContain("查看说明", combined);
        Assert.DoesNotContain("请选择要连接的来源", combined);
        Assert.DoesNotContain("还没有检测到本机订阅账号", combined);
    }

    [Fact]
    public async Task SubscriptionsPagePickerCatalogMatchesMacProviderCatalogOrder()
    {
        var repoRoot = FindRepositoryRoot();
        var macAppState = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "AIUsage",
            "Models",
            "AppState.swift"));
        var (_, source) = await ReadSubscriptionsPageSourcesAsync();

        var expectedProviderIds = new[]
        {
            "codex",
            "copilot",
            "cursor",
            "antigravity",
            "kiro",
            "warp",
            "gemini",
            "kimi",
            "minimax",
            "droid",
            "claude",
            "codex-cost",
            "opencode"
        };

        var catalogBody = ExtractMethodBody(source, "private static IReadOnlyList<ProviderSourceItem> CreateProviderCatalog()");
        var lastIndex = -1;
        foreach (var providerId in expectedProviderIds)
        {
            Assert.Contains($"ProviderCatalogItem(id: \"{providerId}\"", macAppState);
            var index = catalogBody.IndexOf($"\"{providerId}\"", StringComparison.Ordinal);
            Assert.True(index > lastIndex, $"订阅来源目录缺少或顺序不一致：{providerId}");
            lastIndex = index;
        }
    }

    [Fact]
    public async Task SubscriptionsPagePickerUsesOriginalProviderIconAssets()
    {
        var repoRoot = FindRepositoryRoot();
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        var expectedAssets = new[]
        {
            "codex.png",
            "copilot.svg",
            "cursor.svg",
            "antigravity.png",
            "kiro.svg",
            "warp.png",
            "gemini.png",
            "kimi.svg",
            "minimax.svg",
            "droid.png",
            "claude.svg",
            "opencode.svg"
        };

        Assert.Contains("IconSource", combined);
        Assert.Contains("SvgImageSource", source);
        Assert.Contains("BitmapImage", source);
        Assert.Contains("ms-appx:///Assets/ProviderIcons/", source);
        Assert.Contains("Source=\"{Binding IconSource}\"", xaml);

        foreach (var asset in expectedAssets)
        {
            Assert.True(
                File.Exists(Path.Combine(repoRoot, "src", "AIUsage.Windows", "Assets", "ProviderIcons", asset)),
                $"Windows provider asset missing: {asset}");
            Assert.Contains(asset, source);
        }

        Assert.Contains("new ProviderSourceItem(\"codex-cost\", \"Codex\"", source);
        Assert.Contains("\"codex.png\", BrushFactory.Indigo", source);
    }

    [Fact]
    public async Task SubscriptionsPagePickerMirrorsMacProviderPickerControls()
    {
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        var expectedBindingsAndHandlers = new[]
        {
            "OfficialSources",
            "CostTrackingSources",
            "OfficialSectionVisibility",
            "CostTrackingSectionVisibility",
            "SelectionSummaryText",
            "VisibleSourceCountText",
            "PreviewSource",
            "PreviewVisibility",
            "FilteredEmptyStateVisibility",
            "SearchBox_TextChanged",
            "ToggleSelectAllSources",
            "ClearSelectedSourcesButton_Click",
            "ClearSearchButton_Click",
            "SourceTileButton_Click",
            "SourceTileButton_PointerEntered",
            "SourceTileButton_PointerExited",
            "SubmitSelectedSourcesButton_Click"
        };

        foreach (var symbol in expectedBindingsAndHandlers)
        {
            Assert.Contains(symbol, combined);
        }

        Assert.Contains("selected-provider-sources.json", source);
        Assert.Contains("WindowsAppPaths.Create()", source);
        Assert.Contains("ToolTipService.ToolTip=\"{Binding ProviderName}\"", xaml);
        Assert.Contains("PointerEntered=\"SourceTileButton_PointerEntered\"", xaml);
        Assert.Contains("PointerExited=\"SourceTileButton_PointerExited\"", xaml);
    }

    [Fact]
    public async Task SubscriptionsPageTilesUseMacLikeCompactGridSizing()
    {
        var (xaml, _) = await ReadSubscriptionsPageSourcesAsync();
        var normalizedXaml = xaml.Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Contains("MaxWidth=\"1180\"", normalizedXaml);
        Assert.Contains("Padding=\"20\"", normalizedXaml);
        Assert.Contains("ItemWidth=\"150\"", normalizedXaml);
        Assert.Contains("ItemHeight=\"132\"", normalizedXaml);
        Assert.Contains("Width=\"142\"", normalizedXaml);
        Assert.Contains("Height=\"124\"", normalizedXaml);
        Assert.Contains("CornerRadius=\"8\"", normalizedXaml);

        Assert.DoesNotContain("ItemWidth=\"336\"", normalizedXaml);
        Assert.DoesNotContain("ItemWidth=\"360\"", normalizedXaml);
        Assert.DoesNotContain("Width=\"340\"", normalizedXaml);
    }

    [Fact]
    public async Task SubscriptionsPageDoesNotContainOldAccountConfigurationFlow()
    {
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        var removedAccountFlowSymbols = new[]
        {
            "SubscriptionAccountCard",
            "ConnectSourceOption",
            "LoadUserConnectedProviderGroups",
            "LoadDetectedProviderGroups",
            "CreateDetectedProviderGroup",
            "AddOrReplaceDetectedProviderGroup",
            "CreateWaitingAccount",
            "DiscoverAccounts",
            "ConnectSourcePickerVisibility",
            "ConnectSourceOptions",
            "aiusage.local",
            "FACTORY_API_KEY",
            "整页批量",
            "添加应用",
            "连接来源",
            "等待连接"
        };

        foreach (var symbol in removedAccountFlowSymbols)
        {
            Assert.DoesNotContain(symbol, combined);
        }
    }

    [Fact]
    public async Task SubscriptionsPageUsesExpectedProviderLabels()
    {
        var (_, source) = await ReadSubscriptionsPageSourcesAsync();

        Assert.Contains("ProviderSourceKind.Official ? \"官方\" : \"本地\"", source);
        Assert.Contains("\"ide\" => \"IDE\"", source);
        Assert.Contains("\"local\" => \"本地\"", source);
        Assert.Contains("_ => \"CLI\"", source);
        Assert.Contains("ProviderSourceKind.Official, \"codex.png\"", source);
        Assert.Contains("ProviderSourceKind.CostTracking, \"claude.svg\"", source);
        Assert.Contains("ProviderSourceKind.CostTracking, \"codex.png\"", source);
        Assert.Contains("ProviderSourceKind.CostTracking, \"opencode.svg\"", source);
    }

    private static async Task<(string Xaml, string Source)> ReadSubscriptionsPageSourcesAsync()
    {
        var repoRoot = FindRepositoryRoot();
        var pagePath = Path.Combine(repoRoot, "src", "AIUsage.Windows", "Views", "SubscriptionsPage.xaml");
        var codeBehindPath = pagePath + ".cs";

        Assert.True(File.Exists(pagePath), $"缺少订阅页 XAML：{pagePath}");
        Assert.True(File.Exists(codeBehindPath), $"缺少订阅页代码：{codeBehindPath}");

        return (await File.ReadAllTextAsync(pagePath), await File.ReadAllTextAsync(codeBehindPath));
    }

    private static string ExtractMethodBody(string source, string methodName)
    {
        var methodIndex = source.IndexOf(methodName, StringComparison.Ordinal);
        Assert.True(methodIndex >= 0, $"未找到方法：{methodName}");

        var bodyStart = source.IndexOf('{', methodIndex);
        Assert.True(bodyStart >= 0, $"未找到方法体：{methodName}");

        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            depth += source[index] == '{' ? 1 : source[index] == '}' ? -1 : 0;
            if (depth == 0)
            {
                return source[bodyStart..(index + 1)];
            }
        }

        throw new InvalidOperationException($"方法体未闭合：{methodName}");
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
