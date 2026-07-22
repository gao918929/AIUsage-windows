using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AIUsage.Windows.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private const double LowQuotaThreshold = 0.2d;

    private readonly WindowsAppPaths appPaths;
    private readonly WindowsFeatureScanner featureScanner;
    private readonly ProviderRegistry providerRegistry;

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

    public ObservableCollection<DashboardHeatmapViewModel> Heatmaps { get; } = new();

    public ObservableCollection<DashboardAttentionAccountViewModel> AttentionAccounts { get; } = new();

    [ObservableProperty]
    public partial string TodayTokensText { get; set; } = "本机未发现数据";

    [ObservableProperty]
    public partial string MonthTokensText { get; set; } = "扫描日志目录";

    [ObservableProperty]
    public partial string TodayCostText { get; set; } = "暂无成本记录";

    [ObservableProperty]
    public partial string MonthCostText { get; set; } = "等待用量归档";

    public string TotalCostText => $"约 {Overview.TotalCostUsd.ToString("C2", CultureInfo.GetCultureInfo("en-US"))}";

    public string TotalTokensText => $"{Overview.TotalTokens.ToString("N0", CultureInfo.CurrentCulture)} 令牌";

    public string AttentionText => $"{Overview.AttentionCount.ToString("N0", CultureInfo.CurrentCulture)} 项";

    public string GeneratedAtText => Overview.GeneratedAt == DateTimeOffset.UnixEpoch
        ? "尚未加载用量预览"
        : Overview.Cards.Count == 0
            ? $"本机未发现数据，最近扫描于 {Overview.GeneratedAt.ToLocalTime():yyyy-MM-dd HH:mm}"
            : $"用量预览更新于 {Overview.GeneratedAt.ToLocalTime():yyyy-MM-dd HH:mm}";

    public DashboardViewModel()
        : this(WindowsAppPaths.Create(), ProviderRegistry.CreateDefault())
    {
    }

    internal DashboardViewModel(WindowsAppPaths appPaths, ProviderRegistry providerRegistry)
        : this(appPaths, providerRegistry, new WindowsFeatureScanner(appPaths))
    {
    }

    internal DashboardViewModel(
        WindowsAppPaths appPaths,
        ProviderRegistry providerRegistry,
        WindowsFeatureScanner featureScanner)
    {
        this.appPaths = appPaths ?? throw new ArgumentNullException(nameof(appPaths));
        this.providerRegistry = providerRegistry ?? throw new ArgumentNullException(nameof(providerRegistry));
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

        var usage = DashboardLocalUsageLoader.Load(appPaths, providerRegistry);

        Overview = UsageNormalizer.BuildDashboard(usage.Snapshots, LowQuotaThreshold, generatedAt);
        UpdateUsageKpis(usage);
        UpdateHeatmaps(usage);
        UpdateAttentionAccounts(usage, focusedStatuses);
        UpdatePathChecks(focusedStatuses);
        UpdateScanSummary(dashboardStatus, focusedStatuses, usage);
        UpdateAlerts(focusedStatuses, usage);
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

    private void UpdateUsageKpis(DashboardLocalUsageResult usage)
    {
        if (usage.Records.Count == 0)
        {
            TodayTokensText = "本机未发现数据";
            TodayCostText = "暂无成本记录";
            MonthTokensText = "扫描日志目录";
            MonthCostText = "等待用量归档";
            return;
        }

        var today = DateTimeOffset.Now.Date;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var todayRecords = usage.Records.Where(record => record.FetchedAt.ToLocalTime().Date == today).ToArray();
        var monthRecords = usage.Records.Where(record => record.FetchedAt.ToLocalTime().Date >= monthStart).ToArray();

        TodayTokensText = FormatTokenCount(todayRecords.Sum(record => record.TotalTokens));
        TodayCostText = FormatCurrency(todayRecords.Sum(record => record.CostUsd));
        MonthTokensText = FormatTokenCount(monthRecords.Sum(record => record.TotalTokens));
        MonthCostText = FormatCurrency(monthRecords.Sum(record => record.CostUsd));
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

    private void UpdateScanSummary(
        WindowsFeatureStatus dashboardStatus,
        IReadOnlyList<WindowsFeatureStatus> statuses,
        DashboardLocalUsageResult usage)
    {
        var totalChecks = PathChecks.Count;
        var readyChecks = PathChecks.Count(check => check.IsReady);
        var missingRequired = statuses
            .SelectMany(status => status.PathChecks)
            .Count(check => check.IsRequired && !check.Exists);

        ScanStatusText = missingRequired == 0 ? "本机扫描完成" : "本机扫描完成，仍有必需路径缺失";
        ScanSummaryText = usage.Records.Count == 0
            ? $"本机未发现数据；扫描日志目录 {appPaths.LogsDirectory} 和归档目录 {appPaths.UsageArchiveDirectory} 后等待导入。关键路径 {readyChecks}/{totalChecks} 项可用。"
            : $"{dashboardStatus.Summary} 已读取 {usage.Records.Count.ToString("N0", CultureInfo.CurrentCulture)} 条本机用量记录，来自 {usage.ScannedFileCount.ToString("N0", CultureInfo.CurrentCulture)} 个文件。关键路径 {readyChecks}/{totalChecks} 项可用。";
        ReadyCountText = $"{readyChecks.ToString("N0", CultureInfo.CurrentCulture)} 项";
        MissingCountText = $"{missingRequired.ToString("N0", CultureInfo.CurrentCulture)} 项";
    }

    private void UpdateHeatmaps(DashboardLocalUsageResult usage)
    {
        Heatmaps.Clear();

        if (usage.Records.Count == 0)
        {
            foreach (var source in DashboardProviderVisual.EmptySources)
            {
                Heatmaps.Add(DashboardHeatmapViewModel.CreateEmpty(
                    source.Title,
                    $"扫描日志目录 {appPaths.LogsDirectory}",
                    "0 令牌",
                    source.IconGlyph,
                    source.AccentBrush));
            }

            return;
        }

        foreach (var group in usage.Records
                     .GroupBy(record => record.ProviderId, StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(group => group.Sum(record => record.TotalTokens))
                     .ThenBy(group => ProviderNameFor(group.Key), StringComparer.OrdinalIgnoreCase)
                     .Take(3))
        {
            var records = group.ToArray();
            var visual = DashboardProviderVisual.ForProvider(group.Key, ProviderNameFor(group.Key));
            Heatmaps.Add(DashboardHeatmapViewModel.CreateFromRecords(
                visual.Title,
                $"来自 {SourceSummary(records)}",
                $"{records.Sum(record => record.TotalTokens).ToString("N0", CultureInfo.CurrentCulture)} 令牌",
                visual.IconGlyph,
                visual.AccentBrush,
                records));
        }
    }

    private void UpdateAttentionAccounts(
        DashboardLocalUsageResult usage,
        IEnumerable<WindowsFeatureStatus> statuses)
    {
        AttentionAccounts.Clear();

        foreach (var group in usage.Records
                     .Where(record => record.RemainingRatio is <= LowQuotaThreshold)
                     .GroupBy(record => record.ProviderId, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Min(record => record.RemainingRatio ?? 1d))
                     .Take(3))
        {
            var latest = group.OrderByDescending(record => record.FetchedAt).First();
            var remainingRatio = Math.Clamp(group.Min(record => record.RemainingRatio ?? 1d), 0d, 1d);
            AttentionAccounts.Add(new DashboardAttentionAccountViewModel(
                ProviderNameFor(group.Key),
                latest.SourceLabel,
                $"剩余额度 {remainingRatio * 100d:0.#}%",
                $"采集于 {latest.FetchedAt.ToLocalTime():MM-dd HH:mm}",
                Math.Clamp(Math.Round((1d - remainingRatio) * 100d, 1, MidpointRounding.AwayFromZero), 0d, 100d)));
        }

        foreach (var missing in statuses
                     .SelectMany(status => status.PathChecks
                         .Where(check => check.IsRequired && !check.Exists)
                         .Select(check => new { Title = NavigationTitleFor(status.Section), Check = check }))
                     .Take(Math.Max(0, 3 - AttentionAccounts.Count)))
        {
            AttentionAccounts.Add(new DashboardAttentionAccountViewModel(
                missing.Title,
                "本机未发现数据",
                $"未找到{missing.Check.Label}",
                missing.Check.Path,
                0));
        }

        if (AttentionAccounts.Count == 0)
        {
            AttentionAccounts.Add(new DashboardAttentionAccountViewModel(
                usage.Records.Count == 0 ? "本机未发现数据" : "暂无低额度账号",
                usage.Records.Count == 0 ? "等待本机用量记录" : "本机记录未包含低额度信号",
                usage.Records.Count == 0 ? "扫描日志目录" : "无需处理",
                usage.Records.Count == 0 ? appPaths.LogsDirectory : $"最近记录 {usage.LatestRecordAt?.ToLocalTime():MM-dd HH:mm}",
                0));
        }
    }

    private void UpdateAlerts(IEnumerable<WindowsFeatureStatus> statuses, DashboardLocalUsageResult usage)
    {
        Alerts.Clear();

        foreach (var card in Overview.Cards.Where(card => card.Status is DashboardCardStatus.Watch or DashboardCardStatus.Critical))
        {
            Alerts.Add(DashboardAlertItemViewModel.FromUsageCard(card));
        }

        foreach (var status in statuses)
        {
            var sectionTitle = NavigationTitleFor(status.Section);
            foreach (var check in status.PathChecks.Where(check => check.IsRequired && !check.Exists))
            {
                Alerts.Add(new DashboardAlertItemViewModel(
                    "路径待配置",
                    $"{sectionTitle} 未找到 {check.Label}，安装或登录对应工具后点击刷新。",
                    "待处理"));
            }
        }

        if (Alerts.Count == 0)
        {
            Alerts.Add(usage.Records.Count == 0
                ? new DashboardAlertItemViewModel(
                    "本机未发现数据",
                    $"扫描日志目录 {appPaths.LogsDirectory} 和归档目录 {appPaths.UsageArchiveDirectory} 后等待导入。",
                    "空态")
                : new DashboardAlertItemViewModel(
                    "当前没有提醒",
                    $"已读取 {usage.Records.Count.ToString("N0", CultureInfo.CurrentCulture)} 条本机用量记录，关键目录扫描未发现必需项缺失。",
                    "正常"));
        }
    }

    private string ProviderNameFor(string providerId) =>
        providerRegistry.GetProvider(providerId)?.DisplayName ?? providerId;

    private static string NavigationTitleFor(AppSectionId section) =>
        AppSection.DefaultNavigation.FirstOrDefault(item => item.Id == section)?.Title ?? section.ToString();

    private static string SourceSummary(IReadOnlyCollection<DashboardUsageRecord> records)
    {
        var sourceCount = records
            .Select(record => record.SourceLabel)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        return $"{sourceCount.ToString("N0", CultureInfo.CurrentCulture)} 个本机文件";
    }

    private static string FormatTokenCount(long tokens) =>
        tokens > 0 ? tokens.ToString("N0", CultureInfo.CurrentCulture) : "本机未发现数据";

    private static string FormatCurrency(decimal cost) =>
        cost > 0m ? cost.ToString("C2", CultureInfo.GetCultureInfo("en-US")) : "暂无成本记录";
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

public sealed record DashboardHeatmapViewModel(
    string Title,
    string Subtitle,
    string TotalText,
    string IconGlyph,
    SolidColorBrush AccentBrush,
    IReadOnlyList<DashboardHeatmapCellViewModel> Cells)
{
    private const int DayCount = 26 * 7;

    internal static DashboardHeatmapViewModel CreateEmpty(
        string title,
        string subtitle,
        string totalText,
        string iconGlyph,
        SolidColorBrush accentBrush) =>
        new(
            title,
            subtitle,
            totalText,
            iconGlyph,
            accentBrush,
            Enumerable.Range(0, DayCount)
                .Select(_ => new DashboardHeatmapCellViewModel(DashboardBrushes.EmptyCell, "暂无本机记录"))
                .ToArray());

    internal static DashboardHeatmapViewModel CreateFromRecords(
        string title,
        string subtitle,
        string totalText,
        string iconGlyph,
        SolidColorBrush accentBrush,
        IReadOnlyCollection<DashboardUsageRecord> records)
    {
        var start = DateTimeOffset.Now.Date.AddDays(-(DayCount - 1));
        var totalsByDate = records
            .GroupBy(record => record.FetchedAt.ToLocalTime().Date)
            .ToDictionary(group => group.Key, group => group.Sum(record => record.TotalTokens));
        var maxTokens = Math.Max(1L, totalsByDate.Values.DefaultIfEmpty(0L).Max());
        var cells = Enumerable.Range(0, DayCount)
            .Select(index =>
            {
                var date = start.AddDays(index);
                var tokens = totalsByDate.TryGetValue(date, out var total) ? total : 0L;
                var intensity = tokens <= 0
                    ? 0.16d
                    : Math.Clamp(0.24d + (tokens / (double)maxTokens * 0.76d), 0.24d, 1d);

                return new DashboardHeatmapCellViewModel(
                    tokens <= 0 ? DashboardBrushes.EmptyCell : DashboardBrushes.WithOpacity(accentBrush, intensity),
                    $"{date:yyyy-MM-dd} · {tokens.ToString("N0", CultureInfo.CurrentCulture)} 令牌");
            })
            .ToArray();

        return new DashboardHeatmapViewModel(title, subtitle, totalText, iconGlyph, accentBrush, cells);
    }
}

public sealed record DashboardHeatmapCellViewModel(SolidColorBrush FillBrush, string Tooltip);

internal sealed record DashboardProviderVisual(string Title, string IconGlyph, SolidColorBrush AccentBrush)
{
    public static IReadOnlyList<DashboardProviderVisual> EmptySources { get; } =
    [
        new("Claude Code", "\uE753", DashboardBrushes.Claude),
        new("Codex", "\uE943", DashboardBrushes.Codex),
        new("OpenCode", "\uE774", DashboardBrushes.OpenCode)
    ];

    public static DashboardProviderVisual ForProvider(string providerId, string fallbackTitle)
    {
        var text = $"{providerId} {fallbackTitle}";
        if (text.Contains("claude", StringComparison.OrdinalIgnoreCase))
        {
            return new DashboardProviderVisual(fallbackTitle, "\uE753", DashboardBrushes.Claude);
        }

        if (text.Contains("opencode", StringComparison.OrdinalIgnoreCase))
        {
            return new DashboardProviderVisual(fallbackTitle, "\uE774", DashboardBrushes.OpenCode);
        }

        if (text.Contains("codex", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("openai", StringComparison.OrdinalIgnoreCase))
        {
            return new DashboardProviderVisual(fallbackTitle, "\uE943", DashboardBrushes.Codex);
        }

        return new DashboardProviderVisual(fallbackTitle, "\uE8AC", DashboardBrushes.Green);
    }
}

internal static class DashboardBrushes
{
    public static SolidColorBrush Claude { get; } = Create(213, 119, 69);
    public static SolidColorBrush Codex { get; } = Create(114, 125, 255);
    public static SolidColorBrush OpenCode { get; } = Create(39, 200, 183);
    public static SolidColorBrush Green { get; } = Create(48, 209, 88);
    public static SolidColorBrush EmptyCell { get; } = Create(58, 58, 58);

    public static SolidColorBrush WithOpacity(SolidColorBrush brush, double opacity)
    {
        var color = brush.Color;
        return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B));
    }

    private static SolidColorBrush Create(byte red, byte green, byte blue, double opacity = 1) =>
        new(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), red, green, blue));
}

public sealed record DashboardAttentionAccountViewModel(
    string ProviderName,
    string AccountName,
    string QuotaText,
    string ResetText,
    double UsedPercent)
{
    public string BadgeText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ProviderName))
            {
                return "AI";
            }

            return ProviderName.Length <= 2 ? ProviderName : ProviderName[..2];
        }
    }
}

internal sealed record DashboardUsageRecord(
    string ProviderId,
    string ProviderName,
    DateTimeOffset FetchedAt,
    decimal CostUsd,
    long InputTokens,
    long OutputTokens,
    double? RemainingRatio,
    string SourceLabel)
{
    public long TotalTokens => InputTokens + OutputTokens;
}

internal sealed record DashboardLocalUsageResult(
    IReadOnlyList<DashboardUsageRecord> Records,
    IReadOnlyList<ProviderUsageSnapshot> Snapshots,
    int ScannedFileCount)
{
    public DateTimeOffset? LatestRecordAt => Records.Count == 0
        ? null
        : Records.Max(record => record.FetchedAt);
}

internal static class DashboardLocalUsageLoader
{
    private static readonly string[] CandidateExtensions =
    [
        ".json",
        ".jsonl",
        ".log",
        ".txt",
        ".csv"
    ];

    public static DashboardLocalUsageResult Load(WindowsAppPaths paths, ProviderRegistry providerRegistry)
    {
        var files = EnumerateCandidateFiles(paths.UsageArchiveDirectory, paths.LogsDirectory).ToArray();
        var records = files
            .SelectMany(file => ReadFileRecords(file, providerRegistry))
            .Where(record => record.TotalTokens > 0 || record.CostUsd > 0m)
            .OrderByDescending(record => record.FetchedAt)
            .ThenBy(record => record.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var snapshots = records
            .GroupBy(record => record.ProviderId, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var orderedGroup = group.ToArray();
                var providerName = providerRegistry.GetProvider(group.Key)?.DisplayName ?? orderedGroup[0].ProviderName;
                return new ProviderUsageSnapshot(
                    group.Key,
                    providerName,
                    Math.Clamp(orderedGroup.Min(record => record.RemainingRatio ?? 1d), 0d, 1d),
                    orderedGroup.Sum(record => record.CostUsd),
                    orderedGroup.Sum(record => record.InputTokens),
                    orderedGroup.Sum(record => record.OutputTokens),
                    orderedGroup.Max(record => record.FetchedAt));
            })
            .ToArray();

        return new DashboardLocalUsageResult(records, snapshots, files.Length);
    }

    private static IEnumerable<FileInfo> EnumerateCandidateFiles(params string[] directories)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in directories.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
                    .Where(path => CandidateExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                    .Take(260)
                    .ToList();
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var path in files)
            {
                if (seen.Add(path))
                {
                    yield return new FileInfo(path);
                }
            }
        }
    }

    private static IEnumerable<DashboardUsageRecord> ReadFileRecords(FileInfo file, ProviderRegistry providerRegistry)
    {
        if (!file.Exists || file.Length > 2_000_000)
        {
            yield break;
        }

        if (file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var record in ReadJsonFileRecords(file, providerRegistry))
            {
                yield return record;
            }

            yield break;
        }

        if (file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var record in ReadJsonLineRecords(file, providerRegistry))
            {
                yield return record;
            }

            yield break;
        }

        foreach (var record in ReadTextRecords(file, providerRegistry))
        {
            yield return record;
        }
    }

    private static IEnumerable<DashboardUsageRecord> ReadJsonFileRecords(FileInfo file, ProviderRegistry providerRegistry)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(file.FullName));
        }
        catch (IOException)
        {
            yield break;
        }
        catch (JsonException)
        {
            yield break;
        }

        using (document)
        {
            foreach (var record in ReadJsonRecords(document.RootElement, file, providerRegistry))
            {
                yield return record;
            }
        }
    }

    private static IEnumerable<DashboardUsageRecord> ReadJsonLineRecords(FileInfo file, ProviderRegistry providerRegistry)
    {
        IEnumerable<string> lines;
        try
        {
            lines = File.ReadLines(file.FullName).Take(2_000).ToList();
        }
        catch (IOException)
        {
            yield break;
        }
        catch (UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                continue;
            }

            using (document)
            {
                foreach (var record in ReadJsonRecords(document.RootElement, file, providerRegistry))
                {
                    yield return record;
                }
            }
        }
    }

    private static IEnumerable<DashboardUsageRecord> ReadJsonRecords(
        JsonElement element,
        FileInfo file,
        ProviderRegistry providerRegistry)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var record in ReadJsonRecords(item, file, providerRegistry))
                {
                    yield return record;
                }
            }

            yield break;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (TryBuildJsonRecord(element, file, providerRegistry, out var current))
        {
            yield return current;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                foreach (var nested in ReadJsonRecords(property.Value, file, providerRegistry))
                {
                    yield return nested;
                }
            }
        }
    }

    private static bool TryBuildJsonRecord(
        JsonElement element,
        FileInfo file,
        ProviderRegistry providerRegistry,
        out DashboardUsageRecord record)
    {
        var inputTokens = FindLong(element, "inputTokens", "input_tokens", "prompt_tokens", "promptTokens");
        var outputTokens = FindLong(element, "outputTokens", "output_tokens", "completion_tokens", "completionTokens");
        var cacheReadTokens = FindLong(element, "cacheReadTokens", "cache_read_tokens", "cached_input_tokens");
        var cacheWriteTokens = FindLong(element, "cacheWriteTokens", "cache_write_tokens");
        var totalTokens = FindLong(element, "totalTokens", "total_tokens", "tokens");
        var cost = FindDecimal(element, "cost", "costUsd", "cost_usd", "amountUsd", "amount_usd");

        if (inputTokens + outputTokens + cacheReadTokens + cacheWriteTokens == 0 && totalTokens > 0)
        {
            inputTokens = totalTokens;
        }

        if (inputTokens + outputTokens + cacheReadTokens + cacheWriteTokens == 0 && cost <= 0m)
        {
            record = default!;
            return false;
        }

        var sourceHint = FirstNonEmpty(
            FindString(element, "source", "sourceId", "provider", "providerId", "app", "tool"),
            file.FullName);
        var provider = ResolveProvider(sourceHint, file.FullName, providerRegistry);
        var remainingRatio = FindRemainingRatio(element);

        record = new DashboardUsageRecord(
            provider.Id,
            provider.DisplayName,
            FindDate(element) ?? new DateTimeOffset(file.LastWriteTime),
            decimal.Round(cost, 4, MidpointRounding.AwayFromZero),
            inputTokens + cacheReadTokens + cacheWriteTokens,
            outputTokens,
            remainingRatio,
            file.Name);
        return true;
    }

    private static IEnumerable<DashboardUsageRecord> ReadTextRecords(FileInfo file, ProviderRegistry providerRegistry)
    {
        IEnumerable<string> lines;
        try
        {
            lines = File.ReadLines(file.FullName).Take(2_000).ToList();
        }
        catch (IOException)
        {
            yield break;
        }
        catch (UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var line in lines)
        {
            var totalTokens = MatchLong(line, @"(?i)\b(?:totalTokens|total_tokens|tokens)\b\D{0,12}([0-9][0-9,]*)");
            var inputTokens = MatchLong(line, @"(?i)\b(?:inputTokens|input_tokens|prompt_tokens)\b\D{0,12}([0-9][0-9,]*)");
            var outputTokens = MatchLong(line, @"(?i)\b(?:outputTokens|output_tokens|completion_tokens)\b\D{0,12}([0-9][0-9,]*)");
            var cost = MatchDecimal(line, @"(?i)\b(?:cost|costUsd|cost_usd|amountUsd|amount_usd)\b\D{0,12}([0-9]+(?:\.[0-9]+)?)");

            if (inputTokens + outputTokens == 0 && totalTokens > 0)
            {
                inputTokens = totalTokens;
            }

            if (inputTokens + outputTokens == 0 && cost <= 0m)
            {
                continue;
            }

            var provider = ResolveProvider(line, file.FullName, providerRegistry);
            yield return new DashboardUsageRecord(
                provider.Id,
                provider.DisplayName,
                MatchDate(line) ?? new DateTimeOffset(file.LastWriteTime),
                decimal.Round(cost, 4, MidpointRounding.AwayFromZero),
                inputTokens,
                outputTokens,
                MatchRemainingRatio(line),
                file.Name);
        }
    }

    private static ProviderDescriptor ResolveProvider(string hint, string path, ProviderRegistry providerRegistry)
    {
        var exactProvider = providerRegistry.GetProvider(hint);
        if (exactProvider is not null)
        {
            return exactProvider;
        }

        var text = $"{hint} {path}";
        foreach (var provider in providerRegistry.Providers)
        {
            if (text.Contains(provider.Id, StringComparison.OrdinalIgnoreCase) ||
                text.Contains(provider.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                return provider;
            }
        }

        return providerRegistry.GetProvider("codex-cost")
            ?? providerRegistry.Providers.FirstOrDefault(provider => provider.Kind == ProviderKind.LocalCost)
            ?? new ProviderDescriptor("local", "本机记录", "本机用量记录", ProviderKind.LocalCost);
    }

    private static long FindLong(JsonElement element, params string[] names)
    {
        foreach (var property in EnumerateJsonProperties(element))
        {
            if (!names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var value))
            {
                return Math.Max(value, 0L);
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                long.TryParse(property.Value.GetString(), NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value))
            {
                return Math.Max(value, 0L);
            }
        }

        return 0L;
    }

    private static decimal FindDecimal(JsonElement element, params string[] names)
    {
        foreach (var property in EnumerateJsonProperties(element))
        {
            if (!names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDecimal(out var value))
            {
                return Math.Max(value, 0m);
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                decimal.TryParse(property.Value.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
            {
                return Math.Max(value, 0m);
            }
        }

        return 0m;
    }

    private static double? FindRemainingRatio(JsonElement element)
    {
        var ratio = FindOptionalDouble(element, "remainingRatio", "remaining_ratio", "quotaRemainingRatio");
        if (ratio is not null)
        {
            return Math.Clamp(ratio.Value, 0d, 1d);
        }

        var percent = FindOptionalDouble(element, "remainingPercent", "remaining_percent", "quotaRemainingPercent");
        return percent is null ? null : Math.Clamp(percent.Value / 100d, 0d, 1d);
    }

    private static double? FindOptionalDouble(JsonElement element, params string[] names)
    {
        foreach (var property in EnumerateJsonProperties(element))
        {
            if (!names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDouble(out var value))
            {
                return Math.Max(value, 0d);
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                double.TryParse(property.Value.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
            {
                return Math.Max(value, 0d);
            }
        }

        return null;
    }

    private static string? FindString(JsonElement element, params string[] names)
    {
        foreach (var property in EnumerateJsonProperties(element))
        {
            if (names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static DateTimeOffset? FindDate(JsonElement element)
    {
        var text = FindString(element, "date", "day", "timestamp", "createdAt", "created_at", "fetchedAt", "fetched_at");
        return string.IsNullOrWhiteSpace(text) ? null : ParseDate(text);
    }

    private static IEnumerable<JsonProperty> EnumerateJsonProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                yield return property;
                foreach (var nested in EnumerateJsonProperties(property.Value))
                {
                    yield return nested;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var nested in EnumerateJsonProperties(item))
                {
                    yield return nested;
                }
            }
        }
    }

    private static long MatchLong(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success && long.TryParse(match.Groups[1].Value.Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Max(value, 0L)
            : 0L;
    }

    private static decimal MatchDecimal(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? Math.Max(value, 0m)
            : 0m;
    }

    private static double? MatchRemainingRatio(string text)
    {
        var ratio = MatchOptionalDouble(text, @"(?i)\b(?:remainingRatio|remaining_ratio)\b\D{0,12}([0-9]+(?:\.[0-9]+)?)");
        if (ratio is not null)
        {
            return Math.Clamp(ratio.Value, 0d, 1d);
        }

        var percent = MatchOptionalDouble(text, @"(?i)\b(?:remainingPercent|remaining_percent)\b\D{0,12}([0-9]+(?:\.[0-9]+)?)");
        return percent is null ? null : Math.Clamp(percent.Value / 100d, 0d, 1d);
    }

    private static double? MatchOptionalDouble(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? Math.Max(value, 0d)
            : null;
    }

    private static DateTimeOffset? MatchDate(string text)
    {
        var match = Regex.Match(text, @"\b\d{4}-\d{2}-\d{2}(?:[T ][0-9:.+-Z]+)?\b");
        return match.Success ? ParseDate(match.Value) : null;
    }

    private static DateTimeOffset? ParseDate(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value)
            ? value
            : null;

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "本机记录";
}
