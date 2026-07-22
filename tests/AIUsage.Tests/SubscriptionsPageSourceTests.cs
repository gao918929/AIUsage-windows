namespace AIUsage.Tests;

public class SubscriptionsPageSourceTests
{
    [Fact]
    public async Task SubscriptionsPageUsesChineseNonDemoAccountCopy()
    {
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        Assert.DoesNotContain("Text=\"" + "Add" + " App\"", xaml);
        Assert.DoesNotContain("\"" + "Page" + " Batch\"", source);
        Assert.DoesNotContain("Add" + " App 已触发", source);
        Assert.DoesNotContain("Create" + "SampleGroups", source);
        Assert.DoesNotContain("aiusage" + ".local", source);

        Assert.Contains("添加应用", combined);
        Assert.Contains("整页批量", combined);
    }

    [Fact]
    public async Task SubscriptionsPageDiscoversLocalProviderSignalsAndQuotaWindows()
    {
        var (_, source) = await ReadSubscriptionsPageSourcesAsync();

        Assert.Contains("LoadDetectedProviderGroups", source);
        Assert.Contains(".codex", source);
        Assert.Contains(".gemini", source);
        Assert.Contains(".kimi", source);
        Assert.Contains(".aws", source);
        Assert.Contains("FACTORY_API_KEY", source);
        Assert.Contains("待刷新", source);
        Assert.Contains("5小时剩余", source);
        Assert.Contains("7天剩余", source);
    }

    [Fact]
    public async Task SubscriptionsPageDoesNotCreateWaitingAccountsForMissingLocalSources()
    {
        var (_, source) = await ReadSubscriptionsPageSourcesAsync();

        Assert.DoesNotContain("CreateWaitingAccount", source);
        Assert.DoesNotContain("-waiting", source);
        Assert.DoesNotContain("等待连接", source);
        Assert.DoesNotContain("new List<SubscriptionAccountCard> {", source);

        Assert.Contains("CreateDetectedProviderGroup", source);
        Assert.Contains("Where(group => group.Accounts.Count > 0)", source);
    }

    [Fact]
    public async Task SubscriptionsPageAddAppShowsSourcePickerWithoutAddingSchemaAsAccount()
    {
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        Assert.Contains("ConnectSourcePickerVisibility", combined);
        Assert.Contains("ConnectSourceOptions", combined);
        Assert.Contains("请选择要连接的来源", combined);
        Assert.Contains("连接来源", combined);

        Assert.DoesNotContain("var group = CreateProviderGroup(schema)", source);
        Assert.DoesNotContain("allGroups.Add(group)", source);
        Assert.DoesNotContain("ApplyFilters($\"已添加 {group.ProviderName} 来源", source);
    }

    [Fact]
    public async Task SubscriptionsPageShowsChineseEmptyStateWhenNoAccountsAreDetected()
    {
        var (xaml, source) = await ReadSubscriptionsPageSourcesAsync();
        var combined = xaml + "\n" + source;

        Assert.Contains("EmptyStateVisibility", combined);
        Assert.Contains("还没有检测到本机订阅账号", combined);
        Assert.Contains("连接你正在使用的应用账号", combined);
        Assert.Contains("连接来源", combined);
    }

    [Fact]
    public async Task SubscriptionsPageKeepsActionsInsideAvailableWidth()
    {
        var (xaml, _) = await ReadSubscriptionsPageSourcesAsync();
        var normalizedXaml = xaml.Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.DoesNotContain("Grid.Column=\"1\"\n                                Orientation=\"Horizontal\"\n                                Spacing=\"8\"", normalizedXaml);
        Assert.DoesNotContain("ItemWidth=\"360\"", normalizedXaml);

        Assert.Contains("Grid.Row=\"1\"\n                                Orientation=\"Horizontal\"\n                                Spacing=\"8\"\n                                HorizontalAlignment=\"Left\"", normalizedXaml);
        Assert.Contains("ItemWidth=\"336\"", normalizedXaml);
        Assert.Contains("HorizontalAlignment=\"Left\"\n                        Padding=\"18\"", normalizedXaml);
    }

    private static async Task<(string Xaml, string Source)> ReadSubscriptionsPageSourcesAsync()
    {
        var repoRoot = FindRepositoryRoot();
        var pagePath = Path.Combine(repoRoot, "src", "AIUsage.Windows", "Views", "SubscriptionsPage.xaml");
        var codeBehindPath = pagePath + ".cs";

        Assert.True(File.Exists(pagePath), $"缺少订阅账号页 XAML：{pagePath}");
        Assert.True(File.Exists(codeBehindPath), $"缺少订阅账号页代码：{codeBehindPath}");

        return (await File.ReadAllTextAsync(pagePath), await File.ReadAllTextAsync(codeBehindPath));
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
