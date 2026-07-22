namespace AIUsage.Tests;

public sealed class WindowsCpaGatewaySourceTests
{
    [Fact]
    public async Task CpaGatewayUsesWindowsStateInsteadOfSeededDemoData()
    {
        var repoRoot = FindRepositoryRoot();
        var viewModelSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "CpaGatewayPageViewModel.cs"));

        Assert.Contains("WindowsAppPaths.Create()", viewModelSource);
        Assert.Contains("new WindowsFeatureScanner(paths)", viewModelSource);
        Assert.Contains("RuntimeCommandBuilder.ForQuotaServer", viewModelSource);
        Assert.Contains("CliProxyApiDirectory", viewModelSource);
        Assert.Contains("UsageArchiveDirectory", viewModelSource);
        Assert.Contains("LogsDirectory", viewModelSource);

        foreach (var seededDemoValue in new[]
        {
            "OpenAI Team",
            "Gemini Workspace",
            "xAI Console",
            "ck-live-",
            "Hermes",
            "passed availability probe",
            "merged OpenAI, Anthropic, Gemini and xAI catalogs",
            "PID 18432"
        })
        {
            Assert.DoesNotContain(seededDemoValue, viewModelSource);
        }
    }

    [Fact]
    public async Task CpaGatewayRuntimeActionsAttemptRealProcessLifecycle()
    {
        var viewModelSource = await ReadWindowsSourceAsync(
            "ViewModels",
            "CpaGatewayPageViewModel.cs");

        Assert.Contains("Process.Start(startInfo)", viewModelSource);
        Assert.Contains("UseShellExecute = false", viewModelSource);
        Assert.Contains("CreateNoWindow = true", viewModelSource);
        Assert.Contains("startInfo.Environment[pair.Key] = pair.Value", viewModelSource);
        Assert.Contains("Kill(entireProcessTree: true)", viewModelSource);
        Assert.Contains("未检测到 CLIProxyAPI 运行文件", viewModelSource);
        Assert.DoesNotContain("IsRuntimeRunning = !IsRuntimeRunning", viewModelSource);
        Assert.DoesNotContain("已停止页面会话状态", viewModelSource);
    }

    [Fact]
    public async Task CpaGatewayClientKeysUseProtectedStoreAndNeverCopyMaskedDisplayText()
    {
        var viewModelSource = await ReadWindowsSourceAsync(
            "ViewModels",
            "CpaGatewayPageViewModel.cs");
        var codeBehindSource = await ReadWindowsSourceAsync(
            "Views",
            "CpaGatewayPage.xaml.cs");

        Assert.Contains("new DpapiCredentialStore(paths.CredentialsFile)", viewModelSource);
        Assert.Contains("RandomNumberGenerator.GetBytes", viewModelSource);
        Assert.Contains("new StoredCredential(", viewModelSource);
        Assert.Contains("SecretKind = \"api-key\"", viewModelSource);
        Assert.Contains("SaveAsync", viewModelSource);
        Assert.Contains("LoadAsync", viewModelSource);
        Assert.Contains("ResolveClientKeyClipboardTextAsync(key)", codeBehindSource);
        Assert.DoesNotContain("CopyText(key.MaskedValue)", codeBehindSource);
        Assert.DoesNotContain("等待写入：", viewModelSource);
    }

    [Fact]
    public async Task CpaGatewayUpdateActionsAreDisabledOrOpenLocalRuntimeDirectory()
    {
        var viewModelSource = await ReadWindowsSourceAsync(
            "ViewModels",
            "CpaGatewayPageViewModel.cs");
        var xamlSource = await ReadWindowsSourceAsync(
            "Views",
            "CpaGatewayPage.xaml");

        Assert.Contains("HasConfiguredUpdateChannel => false", viewModelSource);
        Assert.Contains("未配置在线更新通道", viewModelSource);
        Assert.Contains("OpenRuntimeDirectory", viewModelSource);
        Assert.Contains("IsEnabled=\"{x:Bind ViewModel.HasConfiguredUpdateChannel", xamlSource);
        Assert.Contains("打开运行目录", xamlSource);
        Assert.DoesNotContain("安装最新版", xamlSource);
        Assert.DoesNotContain("LatestVersionText = DetectInstalledVersionText();\r\n        UpdateStatusText = $\"检查于", viewModelSource);
    }

    private static Task<string> ReadWindowsSourceAsync(params string[] pathParts)
    {
        var repoRoot = FindRepositoryRoot();
        return File.ReadAllTextAsync(Path.Combine(
            new[] { repoRoot, "src", "AIUsage.Windows" }.Concat(pathParts).ToArray()));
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
