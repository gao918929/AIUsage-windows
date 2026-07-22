using System.Collections.Generic;

namespace AIUsage.Core.Models;

public enum AppSectionId
{
    Dashboard,
    Subscriptions,
    CpaGateway,
    ApiProviders,
    Claude,
    Codex,
    OpenCode,
    UsageStats,
    CallAnalytics,
    Inbox,
    Settings
}

public sealed record AppSection(
    AppSectionId Id,
    string Title,
    string? Group = null,
    bool IsHideable = true)
{
    public static IReadOnlyList<AppSection> DefaultNavigation { get; } = new[]
    {
        new AppSection(AppSectionId.Dashboard, "Dashboard", null, false),
        new AppSection(AppSectionId.Subscriptions, "Subscriptions"),
        new AppSection(AppSectionId.CpaGateway, "CPA Gateway"),
        new AppSection(AppSectionId.ApiProviders, "API Providers"),
        new AppSection(AppSectionId.Claude, "Claude", "Proxy"),
        new AppSection(AppSectionId.Codex, "Codex", "Proxy"),
        new AppSection(AppSectionId.OpenCode, "OpenCode", "Proxy"),
        new AppSection(AppSectionId.UsageStats, "Usage Stats"),
        new AppSection(AppSectionId.CallAnalytics, "Call Analytics"),
        new AppSection(AppSectionId.Inbox, "Inbox"),
        new AppSection(AppSectionId.Settings, "Settings", null, false)
    };
}
