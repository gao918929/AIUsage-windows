namespace AIUsage.Tests;

public sealed class WindowsShellLocalizationTests
{
    [Fact]
    public async Task ShellUsesChineseNavigationTitlesAndSettingsRoute()
    {
        var repoRoot = FindRepositoryRoot();
        var shellSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "ShellViewModel.cs"));
        var mainWindowSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "MainWindow.xaml.cs"));
        var traySource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "Services",
            "TrayIconService.cs"));

        Assert.Contains("WindowsFeatureScanner.TitleFor", shellSource);
        Assert.Contains("AppSectionId.Settings => typeof(SettingsPage)", mainWindowSource);
        Assert.Contains("显示主窗口", traySource);
        Assert.Contains("退出", traySource);
    }

    [Fact]
    public async Task FeaturePageUsesChineseFriendlyScanTimeFormat()
    {
        var repoRoot = FindRepositoryRoot();
        var featurePageViewModelSource = await File.ReadAllTextAsync(Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "FeaturePageViewModel.cs"));

        Assert.Contains("yyyy-MM-dd HH:mm", featurePageViewModelSource);
        Assert.DoesNotContain(":g}", featurePageViewModelSource);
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
