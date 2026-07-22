using System.Collections.ObjectModel;
using System.Globalization;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AIUsage.Windows.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly WindowsFeatureScanner featureScanner;

    [ObservableProperty]
    public partial DashboardOverview Overview { get; set; } = DashboardOverview.Empty;

    [ObservableProperty]
    public partial string ScanStatusText { get; set; } = "等待扫描";

    [ObservableProperty]
    public partial string ScanSummaryText { get; set; } = "点击刷新后检测本机 AI 工具目录。";

    [ObservableProperty]
    public partial string ReadyCountText { get; set; } = "0 项";

    [ObservableProperty]
    public partial string MissingCountText { get; set; } = "0 项";

    public ObservableCollection<DashboardProviderCardViewModel> Cards { get; } = new();

    public ObservableCollection<DashboardPathCheckViewModel> PathChecks { get; } = new();

    public ObservableCollection<DashboardAlertItemViewModel> Alerts { get; } = new();

    public string TotalCostText => $"约 {Overview.TotalCostUsd.ToString("C2", CultureInfo.GetCultureInfo("en-US"))}";

    public string TotalTokensText => $"{Overview.TotalTokens.ToString("N0", CultureInfo.CurrentCulture)} 令牌";

    public string AttentionText => $"{Overview.AttentionCount.ToString("N0", CultureInfo.CurrentCulture)} 项";

    public string GeneratedAtText => Overview.GeneratedAt == DateTimeOffset.UnixEpoch
        ? "尚未加载用量预览"
        : $"用量预览更新于 {Overview.GeneratedAt.ToLocalTime():yyyy-MM-dd HH:mm}";

    public DashboardViewModel()
        : this(new WindowsFeatureScanner(WindowsAppPaths.Create()))
    {
    }

    internal DashboardViewModel(WindowsFeatureScanner featureScanner)
    {
        this.featureScanner = featureScanner ?? throw new ArgumentNullException(nameof(featureScanner));
    }

    public void Refresh()
    {
        var generatedAt = DateTimeOffset.UtcNow;
        var dashboardStatus = featureScanner.Scan(AppSectionId.Dashboard);
        var focusedStatuses = new[]
        {
            featureScanner.Scan(AppSectionId.Settings),
            featureScanner.Scan(AppSectionId.UsageStats),
            featureScanner.Scan(AppSectionId.Claude),
            featureScanner.Scan(AppSectionId.Codex),
            featureScanner.Scan(AppSectionId.OpenCode)
        };

        var snapshots = new[]
        {
            new ProviderUsageSnapshot("codex", "Codex CLI", 0.63, 3.84m, 12840, 3742, generatedAt.AddMinutes(-9)),
            new ProviderUsageSnapshot("claude", "Claude Code", 0.18, 8.12m, 22190, 9980, generatedAt.AddMinutes(-14)),
            new ProviderUsageSnapshot("opencode", "OpenCode", 0.07, 1.45m, 6440, 2380, generatedAt.AddMinutes(-21))
        };

        Overview = UsageNormalizer.BuildDashboard(snapshots, 0.2, generatedAt);
        UpdatePathChecks(focusedStatuses);
        UpdateScanSummary(dashboardStatus, focusedStatuses);
        UpdateAlerts(focusedStatuses);
    }

    partial void OnOverviewChanged(DashboardOverview value)
    {
        Cards.Clear();
        foreach (var card in value.Cards)
        {
            Cards.Add(DashboardProviderCardViewModel.FromCard(card));
        }

        OnPropertyChanged(nameof(TotalCostText));
        OnPropertyChanged(nameof(TotalTokensText));
        OnPropertyChanged(nameof(AttentionText));
        OnPropertyChanged(nameof(GeneratedAtText));
    }

    private void UpdatePathChecks(IEnumerable<WindowsFeatureStatus> statuses)
    {
        var checks = statuses
            .SelectMany(status => status.PathChecks.Select(check => DashboardPathCheckViewModel.FromPathCheck(status.Title, check)))
            .Where(check => check.Title is "设置目录" or "日志目录" or "Claude 配置目录" or "Codex 配置目录" or "OpenCode 配置目录")
            .GroupBy(check => check.Title, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(check => check.SortOrder)
            .ToArray();

        PathChecks.Clear();
        foreach (var check in checks)
        {
            PathChecks.Add(check);
        }
    }

    private void UpdateScanSummary(WindowsFeatureStatus dashboardStatus, IReadOnlyList<WindowsFeatureStatus> statuses)
    {
        var totalChecks = PathChecks.Count;
        var readyChecks = PathChecks.Count(check => check.IsReady);
        var missingRequired = statuses
            .SelectMany(status => status.PathChecks)
            .Count(check => check.IsRequired && !check.Exists);

        ScanStatusText = missingRequired == 0 ? "本机扫描完成" : "本机扫描完成，仍有必需路径缺失";
        ScanSummaryText = $"{dashboardStatus.Summary} 关键路径 {readyChecks}/{totalChecks} 项可用。";
        ReadyCountText = $"{readyChecks.ToString("N0", CultureInfo.CurrentCulture)} 项";
        MissingCountText = $"{missingRequired.ToString("N0", CultureInfo.CurrentCulture)} 项";
    }

    private void UpdateAlerts(IEnumerable<WindowsFeatureStatus> statuses)
    {
        Alerts.Clear();

        foreach (var card in Overview.Cards.Where(card => card.Status is DashboardCardStatus.Watch or DashboardCardStatus.Critical))
        {
            Alerts.Add(DashboardAlertItemViewModel.FromUsageCard(card));
        }

        foreach (var status in statuses)
        {
            foreach (var check in status.PathChecks.Where(check => check.IsRequired && !check.Exists))
            {
                Alerts.Add(new DashboardAlertItemViewModel(
                    "路径待配置",
                    $"{status.Title} 未找到 {check.Label}，安装或登录对应工具后点击刷新。",
                    "待处理"));
            }
        }

        if (Alerts.Count == 0)
        {
            Alerts.Add(new DashboardAlertItemViewModel(
                "当前没有提醒",
                "关键目录和示例用量均处于可控状态。",
                "正常"));
        }
    }
}

public sealed record DashboardProviderCardViewModel(
    string ProviderName,
    string StatusText,
    string RemainingText,
    string CostText,
    string InputTokensText,
    string OutputTokensText,
    string TotalTokensText,
    double UsedPercent,
    string FetchedAtText)
{
    public static DashboardProviderCardViewModel FromCard(DashboardCard card)
    {
        return new DashboardProviderCardViewModel(
            card.ProviderName,
            FormatStatus(card.Status),
            $"剩余额度 {card.RemainingPercent:0.#}%",
            $"约 {card.CostUsd.ToString("C2", CultureInfo.GetCultureInfo("en-US"))}",
            $"输入 {card.InputTokens.ToString("N0", CultureInfo.CurrentCulture)}",
            $"输出 {card.OutputTokens.ToString("N0", CultureInfo.CurrentCulture)}",
            $"合计 {card.TotalTokens.ToString("N0", CultureInfo.CurrentCulture)} 令牌",
            Math.Clamp(Math.Round((1d - card.RemainingRatio) * 100d, 1, MidpointRounding.AwayFromZero), 0d, 100d),
            $"采集于 {card.FetchedAt.ToLocalTime():HH:mm}");
    }

    private static string FormatStatus(DashboardCardStatus status)
    {
        return status switch
        {
            DashboardCardStatus.Healthy => "正常",
            DashboardCardStatus.Watch => "关注",
            DashboardCardStatus.Critical => "紧急",
            _ => status.ToString()
        };
    }
}

public sealed record DashboardPathCheckViewModel(
    string Title,
    string StatusText,
    string Path,
    string Description,
    int SortOrder,
    bool IsReady)
{
    public static DashboardPathCheckViewModel FromPathCheck(string sectionTitle, WindowsPathCheck check)
    {
        var title = NormalizeTitle(sectionTitle, check.Label);
        return new DashboardPathCheckViewModel(
            title,
            FormatStatus(check),
            check.Path,
            FormatDescription(check),
            SortFor(title),
            check.Exists);
    }

    private static string NormalizeTitle(string sectionTitle, string label)
    {
        if (label.Contains("日志", StringComparison.OrdinalIgnoreCase))
        {
            return "日志目录";
        }

        if (label.Contains("Claude", StringComparison.OrdinalIgnoreCase))
        {
            return "Claude 配置目录";
        }

        if (label.Contains("Codex", StringComparison.OrdinalIgnoreCase))
        {
            return "Codex 配置目录";
        }

        if (label.Contains("OpenCode AppData", StringComparison.OrdinalIgnoreCase))
        {
            return "OpenCode 数据目录";
        }

        if (label.Contains("OpenCode", StringComparison.OrdinalIgnoreCase))
        {
            return "OpenCode 配置目录";
        }

        return sectionTitle == "设置" ? "设置目录" : label;
    }

    private static string FormatStatus(WindowsPathCheck check)
    {
        if (check.Exists)
        {
            return "已找到";
        }

        return check.IsRequired ? "未找到" : "未创建";
    }

    private static string FormatDescription(WindowsPathCheck check)
    {
        if (check.Exists)
        {
            return check.IsDirectory ? "目录可读取" : "文件可读取";
        }

        return check.IsRequired ? "需要先安装或登录对应工具" : "可由 AIUsage Windows 后续创建";
    }

    private static int SortFor(string title)
    {
        return title switch
        {
            "设置目录" => 0,
            "日志目录" => 1,
            "Claude 配置目录" => 2,
            "Codex 配置目录" => 3,
            "OpenCode 配置目录" => 4,
            _ => 99
        };
    }
}

public sealed record DashboardAlertItemViewModel(
    string Title,
    string Message,
    string ToneText)
{
    public static DashboardAlertItemViewModel FromUsageCard(DashboardCard card)
    {
        var isCritical = card.Status == DashboardCardStatus.Critical;
        return new DashboardAlertItemViewModel(
            isCritical ? $"{card.ProviderName} 额度紧急" : $"{card.ProviderName} 额度偏低",
            $"剩余额度 {card.RemainingPercent:0.#}%，已记录 {card.TotalTokens.ToString("N0", CultureInfo.CurrentCulture)} 令牌。",
            isCritical ? "紧急" : "关注");
    }
}
