using System;
using System.IO;

namespace AIUsage.Core.Services;

public sealed record WindowsAppPaths(
    string SettingsDirectory,
    string SettingsFile,
    string CredentialsFile,
    string LogsDirectory,
    string CliProxyApiDirectory)
{
    public static WindowsAppPaths Create(
        string appName = "AIUsage",
        string? appDataRoot = null,
        string? localAppDataRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);

        var roamingRoot = string.IsNullOrWhiteSpace(appDataRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : appDataRoot;
        var localRoot = string.IsNullOrWhiteSpace(localAppDataRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppDataRoot;

        var settingsDirectory = Path.Combine(roamingRoot, appName);
        var localAppDirectory = Path.Combine(localRoot, appName);

        return new WindowsAppPaths(
            settingsDirectory,
            Path.Combine(settingsDirectory, "settings.json"),
            Path.Combine(settingsDirectory, "credentials.json"),
            Path.Combine(localAppDirectory, "logs"),
            Path.Combine(localAppDirectory, "CLIProxyAPI"));
    }
}
