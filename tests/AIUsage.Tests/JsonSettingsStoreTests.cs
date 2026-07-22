using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using Xunit;

namespace AIUsage.Tests;

public class JsonSettingsStoreTests
{
    [Fact]
    public async Task SettingsStoreRoundTripsAndWritesIndentedJson()
    {
        using var temp = new TemporaryDirectory();
        var settingsPath = System.IO.Path.Combine(temp.Path, "settings.json");
        var store = new JsonSettingsStore(settingsPath);
        var settings = AppSettings.Default with
        {
            Theme = "dark",
            Language = "zh",
            AutoRefreshSeconds = 60,
            IsSidebarVisible = false,
            Currency = "CNY",
            AllowLanProxy = true,
            NotificationsEnabled = false,
            UpdateChecksEnabled = false
        };

        await store.SaveAsync(settings, CancellationToken.None);

        var raw = await File.ReadAllTextAsync(settingsPath);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Contains(Environment.NewLine + "  \"theme\": \"dark\"", raw);
        Assert.Equal(settings, loaded);
    }

    [Fact]
    public async Task SettingsStoreNormalizesInvalidPersistedValues()
    {
        using var temp = new TemporaryDirectory();
        var settingsPath = System.IO.Path.Combine(temp.Path, "settings.json");
        var store = new JsonSettingsStore(settingsPath);

        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "theme": "neon",
              "language": "",
              "autoRefreshSeconds": 1,
              "currency": ""
            }
            """);

        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(AppSettings.Default.Theme, loaded.Theme);
        Assert.Equal(AppSettings.Default.Language, loaded.Language);
        Assert.Equal(AppSettings.Default.AutoRefreshSeconds, loaded.AutoRefreshSeconds);
        Assert.Equal(AppSettings.Default.Currency, loaded.Currency);
    }

    [Fact]
    public void DefaultSettingsUseChineseLanguage()
    {
        Assert.Equal("zh-CN", AppSettings.Default.Language);
    }
}
