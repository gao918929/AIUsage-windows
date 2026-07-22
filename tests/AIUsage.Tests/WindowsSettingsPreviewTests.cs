using System.Text.RegularExpressions;

namespace AIUsage.Tests;

public class WindowsSettingsPreviewTests
{
    [Fact]
    public async Task SettingsViewModelUsesWindowsSettingsStoreAndPersistsChinesePreferences()
    {
        var repoRoot = FindRepositoryRoot();
        var sourcePath = Path.Combine(
            repoRoot,
            "src",
            "AIUsage.Windows",
            "ViewModels",
            "SettingsViewModel.cs");

        Assert.True(File.Exists(sourcePath), $"缺少 Windows 设置视图模型：{sourcePath}");

        var source = await File.ReadAllTextAsync(sourcePath);
        var compactSource = Regex.Replace(source, "\\s+", string.Empty);

        Assert.Contains("JsonSettingsStore", source);
        Assert.Contains("WindowsAppPaths.Create().SettingsFile", compactSource);
        Assert.Contains("跟随系统", source);
        Assert.Contains("中文", source);

        using var temp = new TemporaryDirectory();
        var settingsPath = Path.Combine(temp.Path, "settings.json");
        var store = new JsonSettingsStore(settingsPath);
        var expected = AppSettings.Default with
        {
            Theme = "dark",
            Language = "zh-CN",
            AutoRefreshSeconds = 120,
            Currency = "CNY",
            AllowLanProxy = true,
            NotificationsEnabled = false,
            UpdateChecksEnabled = false
        };

        await store.SaveAsync(expected);

        var json = await File.ReadAllTextAsync(settingsPath);
        var loaded = await store.LoadAsync();

        Assert.Equal(expected, loaded);
        Assert.Contains("\"language\": \"zh-CN\"", json);
        Assert.Contains("\"currency\": \"CNY\"", json);
        Assert.Contains("\"allowLanProxy\": true", json);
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
