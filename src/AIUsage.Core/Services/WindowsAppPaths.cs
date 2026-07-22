using System;
using System.IO;

namespace AIUsage.Core.Services;

public sealed record WindowsAppPaths(
    string SettingsDirectory,
    string SettingsFile,
    string CredentialsFile,
    string LogsDirectory,
    string ProfilesDirectory,
    string UsageArchiveDirectory,
    string CliProxyApiDirectory,
    string CodexDirectory,
    string ClaudeDirectory,
    string OpenCodeAppDataDirectory,
    string OpenCodeConfigDirectory)
{
    public static WindowsAppPaths Create(
        string appName = "AIUsage",
        string? appDataRoot = null,
        string? localAppDataRoot = null,
        string? userProfileRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);

        var roamingRoot = string.IsNullOrWhiteSpace(appDataRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : appDataRoot;
        var localRoot = string.IsNullOrWhiteSpace(localAppDataRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppDataRoot;
        var userRoot = string.IsNullOrWhiteSpace(userProfileRoot)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfileRoot;

        var settingsDirectory = Path.Combine(roamingRoot, appName);
        var localAppDirectory = Path.Combine(localRoot, appName);

        return new WindowsAppPaths(
            settingsDirectory,
            Path.Combine(settingsDirectory, "settings.json"),
            Path.Combine(settingsDirectory, "credentials.json"),
            Path.Combine(localAppDirectory, "logs"),
            Path.Combine(localAppDirectory, "profiles"),
            Path.Combine(localAppDirectory, "usage-archive"),
            Path.Combine(localAppDirectory, "CLIProxyAPI"),
            Path.Combine(userRoot, ".codex"),
            Path.Combine(userRoot, ".claude"),
            Path.Combine(roamingRoot, "opencode"),
            Path.Combine(userRoot, ".config", "opencode"));
    }
}
