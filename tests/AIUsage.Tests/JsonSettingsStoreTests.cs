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
            AutoRefreshSeconds = 60
        };

        await store.SaveAsync(settings, CancellationToken.None);

        var raw = await File.ReadAllTextAsync(settingsPath);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Contains(Environment.NewLine + "  \"theme\": \"dark\"", raw);
        Assert.Equal(settings, loaded);
    }
}
