namespace AIUsage.Tests;

public sealed class WindowsPublishingTests
{
    [Fact]
    public async Task WindowsProjectDeclaresSingleFilePublishRuntimeSettings()
    {
        var repoRoot = FindRepositoryRoot();
        var projectSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "AIUsage.Windows.csproj"));

        Assert.Contains("<EnableMsixTooling>true</EnableMsixTooling>", projectSource);
        Assert.Contains("<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>", projectSource);
        Assert.Contains("<SelfContained>true</SelfContained>", projectSource);
        Assert.Contains("<PublishSingleFile>true</PublishSingleFile>", projectSource);
        Assert.Contains("<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>", projectSource);
        Assert.Contains("DISABLE_XAML_GENERATED_MAIN", projectSource);
    }

    [Fact]
    public async Task WindowsProgramSetsRuntimeBaseDirectoryBeforeWinUiStartup()
    {
        var repoRoot = FindRepositoryRoot();
        var programSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Program.cs"));

        Assert.Contains("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", programSource);
        Assert.Contains("AppContext.BaseDirectory", programSource);
        Assert.True(
            programSource.IndexOf("Environment.SetEnvironmentVariable", StringComparison.Ordinal) <
            programSource.IndexOf("Application.Start", StringComparison.Ordinal));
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
