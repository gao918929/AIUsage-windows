using AIUsage.Core.Services;
using Xunit;

namespace AIUsage.Tests;

public class WindowsAppPathsTests
{
    [Fact]
    public void CreateUsesProvidedRootsForAppScopedPaths()
    {
        using var appDataRoot = new TemporaryDirectory();
        using var localAppDataRoot = new TemporaryDirectory();

        var paths = WindowsAppPaths.Create(
            "AIUsage.Tests",
            appDataRoot.Path,
            localAppDataRoot.Path);

        Assert.Equal(
            System.IO.Path.Combine(appDataRoot.Path, "AIUsage.Tests"),
            paths.SettingsDirectory);
        Assert.Equal(
            System.IO.Path.Combine(appDataRoot.Path, "AIUsage.Tests", "settings.json"),
            paths.SettingsFile);
        Assert.Equal(
            System.IO.Path.Combine(appDataRoot.Path, "AIUsage.Tests", "credentials.json"),
            paths.CredentialsFile);
        Assert.Equal(
            System.IO.Path.Combine(localAppDataRoot.Path, "AIUsage.Tests", "logs"),
            paths.LogsDirectory);
        Assert.Equal(
            System.IO.Path.Combine(localAppDataRoot.Path, "AIUsage.Tests", "CLIProxyAPI"),
            paths.CliProxyApiDirectory);
    }
}
