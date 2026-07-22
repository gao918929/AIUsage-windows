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
        new AppSection(AppSectionId.Dashboard, "总览", null, false),
        new AppSection(AppSectionId.Subscriptions, "订阅账号"),
        new AppSection(AppSectionId.CpaGateway, "CPA 网关"),
        new AppSection(AppSectionId.ApiProviders, "API 提供商"),
        new AppSection(AppSectionId.Claude, "Claude 管理", "代理管理"),
        new AppSection(AppSectionId.Codex, "Codex 管理", "代理管理"),
        new AppSection(AppSectionId.OpenCode, "OpenCode 管理", "代理管理"),
        new AppSection(AppSectionId.UsageStats, "用量统计"),
        new AppSection(AppSectionId.CallAnalytics, "调用分析"),
        new AppSection(AppSectionId.Inbox, "收件箱"),
        new AppSection(AppSectionId.Settings, "设置", null, false)
    };
}
