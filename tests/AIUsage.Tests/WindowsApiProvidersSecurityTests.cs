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
    public async Task ApiProviderSyncActionDoesNotPretendDistributionCompleted()
    {
        var repoRoot = FindRepositoryRoot();
        var pageSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ApiProvidersPage.xaml.cs"));

        Assert.DoesNotContain("provider.MarkSynced();", pageSource);
        Assert.Contains("尚未接入自动分发", pageSource);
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
