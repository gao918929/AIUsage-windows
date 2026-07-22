namespace AIUsage.Tests;

public sealed class WindowsCodexProxyPageSourceTests
{
    [Fact]
    public async Task CodexProxyPageCreatesAccountsFromLocalAuthJson()
    {
        var source = await ReadCodexProxyPageSourceAsync();
        var createAccounts = ExtractMethodBody(source.CodeBehind, "private static IReadOnlyList<CodexAccountItem> CreateAccounts");

        Assert.Contains("CreateAccounts(codexRoot)", source.CodeBehind);
        Assert.Contains("Path.Combine(codexRoot, \"auth.json\")", createAccounts);
        Assert.Contains("File.Exists(authPath)", createAccounts);
        Assert.Contains("JsonDocument.Parse", createAccounts);
        Assert.Contains("new CodexAccountItem", createAccounts);
    }

    [Fact]
    public async Task CodexProxyPageRefreshAccountsButtonRereadsLocalAuthState()
    {
        var source = await ReadCodexProxyPageSourceAsync();
        var refreshAccounts = ExtractMethodBody(source.CodeBehind, "private void RefreshAccountsButton_Click");

        Assert.Contains("ReplaceCollection(Accounts, CreateAccounts(codexRoot))", refreshAccounts);
        Assert.Contains("RefreshLocalFileHealthChecks()", refreshAccounts);
        Assert.Contains("RaiseRuntimeProperties()", refreshAccounts);
    }

    [Fact]
    public async Task CodexProxyPageKeepsTokenLabelLocalized()
    {
        var source = await ReadCodexProxyPageSourceAsync();

        Assert.DoesNotContain("Text=\"Tokens\"", source.Xaml);
        Assert.Contains("Text=\"令牌\"", source.Xaml);
    }

    [Fact]
    public async Task CodexProxyPageDoesNotCopyFixedClientKey()
    {
        var source = await ReadCodexProxyPageSourceAsync();
        var environmentText = ExtractMethodBody(source.CodeBehind, "private string BuildGlobalEnvironmentText");

        Assert.DoesNotContain("aiusage-codex-client-key", source.CodeBehind);
        Assert.Contains("CODEX_AUTH_FILE={CodexAuthPath}", environmentText);
        Assert.Contains("请从本机 Codex 登录或供应商控制台生成", environmentText);
    }

    private static async Task<CodexProxyPageSource> ReadCodexProxyPageSourceAsync()
    {
        var repoRoot = FindRepositoryRoot();
        var xamlPath = Path.Combine(repoRoot, "src", "AIUsage.Windows", "Views", "CodexProxyPage.xaml");

        return new CodexProxyPageSource(
            await File.ReadAllTextAsync(xamlPath),
            await File.ReadAllTextAsync(xamlPath + ".cs"));
    }

    private static string ExtractMethodBody(string source, string methodDeclaration)
    {
        var methodIndex = source.IndexOf(methodDeclaration, StringComparison.Ordinal);
        Assert.True(methodIndex >= 0, $"未找到方法：{methodDeclaration}");

        var bodyStart = source.IndexOf('{', methodIndex);
        Assert.True(bodyStart >= 0, $"未找到方法体：{methodDeclaration}");

        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[bodyStart..(index + 1)];
                }
            }
        }

        throw new InvalidOperationException($"方法体未闭合：{methodDeclaration}");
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

    private sealed record CodexProxyPageSource(string Xaml, string CodeBehind);
}
