using System.Text.Json;
using AIUsage.Windows.Services;

namespace AIUsage.Tests;

public sealed class WindowsApiProvidersSecurityTests
{
    [Fact]
    public async Task ApiProviderStoreKeepsApiKeysOutOfPlainJson()
    {
        var repoRoot = FindRepositoryRoot();
        var storeSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Services",
            "ApiProviderJsonStore.cs"));

        Assert.Contains("DpapiCredentialStore", storeSource);
        Assert.Contains("CredentialId", storeSource);
        Assert.Contains("[JsonIgnore]", storeSource);
        Assert.DoesNotContain("normalized.ApiKey = normalized.ApiKey.Trim();", storeSource);
        Assert.DoesNotContain("public string ApiKey { get; set; } = string.Empty;", storeSource);
    }

    [Fact]
    public async Task ApiProviderSaveAndSyncActionsUseDistributorInsteadOfMissingDistributionMessage()
    {
        var repoRoot = FindRepositoryRoot();
        var pageSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ApiProvidersPage.xaml.cs"));

        Assert.DoesNotContain("provider.MarkSynced();", pageSource);
        Assert.DoesNotContain("尚未接入自动分发", pageSource);
        Assert.Contains("ApiProviderDistributor", pageSource);
        Assert.Contains("SyncProviderDistribution", pageSource);
    }

    [Fact]
    public async Task ApiProviderNewActionOpensDraftEditorWithoutSavingOrResettingFilters()
    {
        var repoRoot = FindRepositoryRoot();
        var pageSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ApiProvidersPage.xaml.cs"));
        var newActionBody = ExtractMethodBody(pageSource, "NewProviderButton_Click");

        Assert.Contains("ShowProviderEditorAsync(draft, isNew: true)", newActionBody);
        Assert.DoesNotContain("apiProviderStore.Upsert", newActionBody);
        Assert.DoesNotContain("ReloadProvidersFromStore", newActionBody);
        Assert.DoesNotContain("SearchBox.Text = string.Empty", newActionBody);
        Assert.DoesNotContain("selectedFilter = AllFilterId", newActionBody);
        Assert.DoesNotContain("已新增", newActionBody);
    }

    [Fact]
    public async Task ApiProviderEditorRequiresBaseUrlAndAtLeastOneModelBeforeSaving()
    {
        var repoRoot = FindRepositoryRoot();
        var pageSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ApiProvidersPage.xaml.cs"));
        var validationIndex = pageSource.IndexOf("需要填写 Base URL，并至少添加一个模型。", StringComparison.Ordinal);
        var saveIndex = pageSource.IndexOf("apiProviderStore.Upsert(draft)", StringComparison.Ordinal);

        Assert.True(validationIndex >= 0, "编辑器缺少保存前校验提示。");
        Assert.True(saveIndex >= 0, "编辑器缺少保存动作。");
        Assert.True(validationIndex < saveIndex, "校验必须发生在写入本机 JSON store 之前。");
        Assert.Contains("string.IsNullOrWhiteSpace(draft.BaseUrl)", pageSource);
        Assert.Contains("draft.Models.Count == 0", pageSource);
        Assert.Contains("args.Cancel = true", pageSource);
    }

    [Fact]
    public async Task ApiProviderEmptyStateButtonOnlyPromisesToOpenEditor()
    {
        var repoRoot = FindRepositoryRoot();
        var pageXaml = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ApiProvidersPage.xaml"));

        Assert.DoesNotContain("创建并保存到本机 JSON store", pageXaml);
        Assert.Contains("打开新建编辑器", pageXaml);
    }

    [Fact]
    public void ApiProviderDistributorUpsertsAndRemovesJsonLinkNodesForSelectedTargets()
    {
        using var temp = new TemporaryDirectory();
        var paths = TestPaths(temp.Path);
        var distributor = new ApiProviderDistributor(paths, cpaPort: 15740);
        var provider = CreateProvider(ApiProviderFormats.OpenAIResponses);

        var first = distributor.SetDistribution(provider, new[]
        {
            ApiProviderDistributionTargets.Codex,
            ApiProviderDistributionTargets.Claude,
            ApiProviderDistributionTargets.OpenCode
        });

        Assert.True(first.Succeeded, first.Message);
        Assert.Contains("已分发", first.Message);
        AssertJsonNode(
            Path.Combine(paths.SettingsDirectory, "aiusage-codex-nodes.json"),
            "nodes",
            provider.Id,
            "baseUrl",
            "https://api.example.com/v1");
        AssertJsonNode(
            Path.Combine(paths.SettingsDirectory, "aiusage-claude-nodes.json"),
            "nodes",
            provider.Id,
            "endpoint",
            "https://api.example.com/v1");
        AssertJsonNode(
            Path.Combine(paths.SettingsDirectory, "aiusage-opencode-nodes.json"),
            "nodes",
            provider.Id,
            "baseUrl",
            "https://api.example.com/v1");

        var second = distributor.SetDistribution(provider, new[] { ApiProviderDistributionTargets.OpenCode });

        Assert.True(second.Succeeded, second.Message);
        AssertJsonNodeMissing(
            Path.Combine(paths.SettingsDirectory, "aiusage-codex-nodes.json"),
            provider.Id);
        AssertJsonNodeMissing(
            Path.Combine(paths.SettingsDirectory, "aiusage-claude-nodes.json"),
            provider.Id);
        AssertJsonNode(
            Path.Combine(paths.SettingsDirectory, "aiusage-opencode-nodes.json"),
            "nodes",
            provider.Id,
            "baseUrl",
            "https://api.example.com/v1");
    }

    [Fact]
    public void ApiProviderDistributorBlocksCpaLoopbackAndClearsCpaLink()
    {
        using var temp = new TemporaryDirectory();
        var paths = TestPaths(temp.Path);
        var links = new ApiProviderCpaLinkStore(paths);
        var provider = CreateProvider(ApiProviderFormats.OpenAIChatCompletions);
        provider.BaseUrl = "http://127.0.0.1:15740/v1";
        links.SetLink(provider.Id, "looped-provider");

        var result = new ApiProviderDistributor(paths, cpaPort: 15740)
            .SetDistribution(provider, new[] { ApiProviderDistributionTargets.Cpa });

        Assert.False(result.Succeeded);
        Assert.Contains("Base URL 指向本机 CPA", result.Message);
        Assert.Null(links.CpaNameFor(provider.Id));
    }

    [Fact]
    public async Task ApiProviderStoreRemovesCredentialWhenKeyClearedOrProviderDeleted()
    {
        using var temp = new TemporaryDirectory();
        var storePath = Path.Combine(temp.Path, "api-providers.json");
        var credentialsPath = Path.Combine(temp.Path, "credentials.json");
        var store = new ApiProviderJsonStore(storePath, credentialsPath);
        var credentialStore = new DpapiCredentialStore(credentialsPath);
        var provider = CreateProvider(ApiProviderFormats.OpenAIChatCompletions);
        provider.ApiKey = "sk-original";

        var saved = store.Upsert(provider);
        Assert.Equal("sk-original", Assert.Single(store.Load()).ApiKey);
        Assert.Contains(await credentialStore.LoadAsync(), item => item.Id == saved.CredentialId);

        saved.ApiKey = string.Empty;
        store.Upsert(saved);

        var cleared = Assert.Single(store.Load());
        Assert.True(string.IsNullOrEmpty(cleared.ApiKey));
        Assert.True(string.IsNullOrEmpty(cleared.CredentialId));
        Assert.DoesNotContain(await credentialStore.LoadAsync(), item => item.Id == saved.CredentialId);

        provider.ApiKey = "sk-new";
        var savedAgain = store.Upsert(provider);
        store.Delete(savedAgain.Id);

        Assert.Empty(store.Load());
        Assert.DoesNotContain(await credentialStore.LoadAsync(), item => item.Id == savedAgain.CredentialId);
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

    private static ApiProviderRecord CreateProvider(string format) =>
        new()
        {
            Id = "provider-json-link-test",
            Name = "测试提供商",
            BaseUrl = "https://api.example.com/v1",
            ApiKey = "sk-test",
            ApiFormat = format,
            Models =
            [
                new ApiProviderModelPrice
                {
                    Name = "gpt-test",
                    InputPerMillion = 1.25m,
                    OutputPerMillion = 2.5m,
                    Currency = "USD"
                }
            ],
            DefaultModel = "gpt-test",
            CreatedAt = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero)
        };

    private static WindowsAppPaths TestPaths(string root) =>
        WindowsAppPaths.Create(
            "AIUsage.Tests",
            Path.Combine(root, "roaming"),
            Path.Combine(root, "local"),
            Path.Combine(root, "home"));

    private static void AssertJsonNode(
        string path,
        string arrayProperty,
        string linkedProviderId,
        string urlProperty,
        string expectedUrl)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var nodes = document.RootElement.GetProperty(arrayProperty).EnumerateArray().ToList();
        var node = Assert.Single(nodes, item =>
            item.TryGetProperty("linkedProviderId", out var id) &&
            id.GetString() == linkedProviderId);

        Assert.Equal(expectedUrl, node.GetProperty(urlProperty).GetString());
        Assert.Equal("gpt-test", node.GetProperty("defaultModel").GetString());
        Assert.Contains("链接节点", node.GetProperty("description").GetString());
    }

    private static void AssertJsonNodeMissing(string path, string linkedProviderId)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var nodes = document.RootElement.GetProperty("nodes").EnumerateArray();
        Assert.DoesNotContain(nodes, item =>
            item.TryGetProperty("linkedProviderId", out var id) &&
            id.GetString() == linkedProviderId);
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
