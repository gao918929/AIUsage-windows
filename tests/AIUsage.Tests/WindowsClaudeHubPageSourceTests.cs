namespace AIUsage.Tests;

public sealed class WindowsClaudeHubPageSourceTests
{
    [Fact]
    public async Task ClaudeHubPagePersistsNodesUnderSettingsDirectory()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();

        Assert.Contains("WindowsAppPaths.Create()", source);
        Assert.Contains("aiusage-claude-nodes.json", source);
        Assert.Contains("Path.Combine(settingsDirectory, ClaudeNodeStoreFileName)", source);
        Assert.Contains("LoadClaudeNodeStore()", source);
        Assert.Contains("SaveClaudeNodeStore()", source);
        Assert.Contains("TrySaveClaudeNodeStore()", source);
        Assert.Contains("本机未发现节点配置，已提供模板", source);
        Assert.Contains("ManagedConfigBlock.ApplyWithBackupAsync", source);
        Assert.Contains("ManagedConfigBlock.RestoreFromBackupAsync", source);
    }

    [Fact]
    public async Task ClaudeHubPageDoesNotShipProductionUsageOrHealthSeeds()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();

        foreach (var seededDemoValue in new[]
        {
            "CreateClaudeNodes",
            "CreateDesktopModels",
            "1284",
            "18.42",
            "6.73",
            "200 · 168ms",
            "200 · 142ms",
            "200 · 219ms",
            "Claude Sonnet 4",
            "claude-sonnet-4-20250514",
            "claude-opus-4-20250514",
            "claude-3-5-haiku-latest"
        })
        {
            Assert.DoesNotContain(seededDemoValue, source);
        }

        Assert.Contains("CreateTemplateNodes", source);
        Assert.Contains("HasLocalUsage", source);
        Assert.Contains("未记录", source);
        Assert.Contains("未测试", source);
        Assert.Contains("来自选中节点模型/模板", source);
    }

    [Fact]
    public async Task ClaudeHubPageAvoidsCaseSensitiveRecordNamedArguments()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();

        Assert.DoesNotContain("loaded:", source);
        Assert.DoesNotContain("error:", source);
    }

    [Fact]
    public async Task ClaudeHubPageHandlesMissingSelectedNodeExplicitly()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();

        Assert.DoesNotContain("private ClaudeNodeItem selectedClaudeNode;", source);
        Assert.Contains("private ClaudeNodeItem? selectedClaudeNode;", source);
        Assert.Contains("EnsureSelectedClaudeNode()", source);
    }

    [Fact]
    public async Task ClaudeHubPageTestsNodeConnectivityWithRealHttpProbe()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();
        var actionHandler = ExtractMethodBody(source, "ClaudeNodeActionButton_Click");

        Assert.DoesNotContain("MarkConnectivityUntested", actionHandler);
        Assert.Contains("ProbeClaudeNodeConnectivityAsync", actionHandler);
        Assert.Contains("HttpClient", source);
        Assert.Contains("SendAsync", source);
        Assert.Contains("MarkConnectivitySucceeded", source);
        Assert.Contains("MarkConnectivityFailed", source);
        Assert.Contains("真实 HTTP 探测失败", source);
        Assert.DoesNotContain("暂未执行真实连通性探测", source);
    }

    [Fact]
    public async Task ClaudeHubPageActuallyAttemptsToOpenClaudeDesktop()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();
        var openHandler = ExtractMethodBody(source, "OpenClaudeDesktopButton_Click");

        Assert.Contains("TryOpenClaudeDesktopAsync", openHandler);
        Assert.Contains("Launcher.LaunchUriAsync(new Uri(\"claude://\"))", source);
        Assert.Contains("ProcessStartInfo", source);
        Assert.Contains("claude.exe", source);
        Assert.Contains("未找到 Claude Desktop", source);
        Assert.DoesNotContain("打开请求已发送", openHandler);
    }

    [Fact]
    public async Task ClaudeScienceOnlyReportsLiveAfterRuntimeEvidence()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();
        var startHandler = ExtractMethodBody(source, "StartScienceButton_Click");
        var browserHandler = ExtractMethodBody(source, "OpenScienceBrowserButton_Click");

        Assert.DoesNotContain("scienceLive = true;", startHandler);
        Assert.Contains("StartScienceRuntimeAsync", startHandler);
        Assert.Contains("File.Exists(RuntimeExecutablePath)", source);
        Assert.Contains("IsScienceRuntimeReachableAsync", source);
        Assert.Contains("BuildScienceStartupCommandText", source);
        Assert.Contains("未找到 Claude Science runtime", source);
        Assert.Contains("TryCopyToClipboard(BuildScienceStartupCommandText())", source);
        Assert.Contains("IsScienceRuntimeReachableAsync", browserHandler);
        Assert.Contains("未检测到运行中的 Claude Science runtime", source);
    }

    [Fact]
    public async Task ClaudeHubPageUsesChineseUnitsAndLocalClientKey()
    {
        var source = await ReadClaudeHubPageCodeBehindAsync();
        var xaml = await ReadClaudeHubPageXamlAsync();

        Assert.DoesNotContain(" req\"", source);
        Assert.Contains("次请求", source);
        Assert.DoesNotContain("aiusage-claude-client-key", source);
        Assert.DoesNotContain("aiusage-claude-desktop-client-key", source);
        Assert.DoesNotContain("science-gateway-key", xaml);
        Assert.Contains("LocalClientKey", source);
        Assert.Contains("CreateLocalClientKey()", source);
        Assert.Contains("本机配置密钥", source);
        Assert.Contains("本机配置密钥", xaml);
    }

    private static async Task<string> ReadClaudeHubPageCodeBehindAsync()
    {
        var repoRoot = FindRepositoryRoot();
        return await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ClaudeHubPage.xaml.cs"));
    }

    private static async Task<string> ReadClaudeHubPageXamlAsync()
    {
        var repoRoot = FindRepositoryRoot();
        return await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Views",
            "ClaudeHubPage.xaml"));
    }

    private static string ExtractMethodBody(string source, string methodName)
    {
        var methodIndex = source.IndexOf(methodName, StringComparison.Ordinal);
        if (methodIndex < 0)
        {
            throw new InvalidOperationException($"未找到方法：{methodName}");
        }

        var openBraceIndex = source.IndexOf('{', methodIndex);
        if (openBraceIndex < 0)
        {
            throw new InvalidOperationException($"未找到方法体：{methodName}");
        }

        var depth = 0;
        for (var index = openBraceIndex; index < source.Length; index++)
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
                    return source[openBraceIndex..(index + 1)];
                }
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
