using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AIUsage.Windows.Views;

public sealed partial class CallAnalyticsPage : Page, INotifyPropertyChanged
{
    private const string AllId = "all";
    private const string ClaudeId = "claude";
    private const string CodexId = "codex";
    private const string OpenCodeId = "opencode";
    private const string TodayRangeId = "today";
    private const string WeekRangeId = "week";
    private const string MonthRangeId = "month";
    private const string McpLensId = "mcp";
    private const string SkillLensId = "skill";
    private const string ToolLensId = "tool";

    private readonly WindowsAppPaths appPaths;
    private readonly WindowsFeatureScanner featureScanner;
    private WindowsFeatureStatus callAnalyticsStatus;
    private List<CallAnalyticsEventRecord> allEvents;
    private IReadOnlyList<CallAnalyticsInventoryCatalogItem> inventoryCatalog;
    private string selectedSource = AllId;
    private string selectedRange = MonthRangeId;
    private string selectedLens = McpLensId;
    private string highlightedRankingId = string.Empty;
    private string eventSearchText = string.Empty;
    private bool showOnlyZeroCalls;
    private DateTime lastScanTime = DateTime.Now;
    private int rescanSerial;
    private string statusMessage = "本机未发现数据；扫描日志目录后等待导入。";
    private string trendSubtitle = string.Empty;
    private string trendTotalText = string.Empty;
    private string modelRankingSummary = string.Empty;
    private string accountRankingSummary = string.Empty;
    private string invocationRankingSubtitle = string.Empty;
    private string zeroCallSummaryText = string.Empty;
    private string eventListSummaryText = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<CallAnalyticsFilterOption> SourceOptions { get; } = new();
    public ObservableCollection<CallAnalyticsFilterOption> RangeOptions { get; } = new();
    public ObservableCollection<CallAnalyticsFilterOption> LensOptions { get; } = new();
    public ObservableCollection<CallAnalyticsKpiItem> KpiItems { get; } = new();
    public ObservableCollection<CallAnalyticsTrendPoint> TrendPoints { get; } = new();
    public ObservableCollection<CallAnalyticsRankingItem> ModelRankings { get; } = new();
    public ObservableCollection<CallAnalyticsRankingItem> AccountRankings { get; } = new();
    public ObservableCollection<CallAnalyticsRankingItem> InvocationRankings { get; } = new();
    public ObservableCollection<CallAnalyticsInventoryStatus> ZeroCallItems { get; } = new();
    public ObservableCollection<CallAnalyticsEventRow> VisibleEvents { get; } = new();
    public ObservableCollection<CallAnalyticsSourceStatus> SourceStatuses { get; } = new();

    public CallAnalyticsPage()
    {
        InitializeComponent();
        DataContext = this;

        appPaths = WindowsAppPaths.Create();
        featureScanner = new WindowsFeatureScanner(appPaths);
        callAnalyticsStatus = featureScanner.Scan(AppSectionId.CallAnalytics);
        allEvents = LoadLocalEvents(appPaths, callAnalyticsStatus, DateTime.Now);
        inventoryCatalog = CreateInventoryCatalog(appPaths, callAnalyticsStatus);
        ApplyAnalytics(allEvents.Count == 0
            ? $"本机未发现数据；扫描日志目录 {appPaths.LogsDirectory} 和归档目录 {appPaths.UsageArchiveDirectory} 后等待导入。"
            : $"已从本机日志和用量归档载入 {allEvents.Count} 条调用事件。");
    }

    public string ScanSummaryText => $"本地调用快照 · {CurrentSourceLabel()} · {CurrentRangeLabel()} · {LastScanText}";

    public string LastScanText => $"上次扫描 {lastScanTime:HH:mm:ss}";

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public string TrendSubtitle
    {
        get => trendSubtitle;
        private set => SetProperty(ref trendSubtitle, value);
    }

    public string TrendTotalText
    {
        get => trendTotalText;
        private set => SetProperty(ref trendTotalText, value);
    }

    public string ModelRankingSummary
    {
        get => modelRankingSummary;
        private set => SetProperty(ref modelRankingSummary, value);
    }

    public string AccountRankingSummary
    {
        get => accountRankingSummary;
        private set => SetProperty(ref accountRankingSummary, value);
    }

    public string InvocationRankingSubtitle
    {
        get => invocationRankingSubtitle;
        private set => SetProperty(ref invocationRankingSubtitle, value);
    }

    public string ZeroCallSummaryText
    {
        get => zeroCallSummaryText;
        private set => SetProperty(ref zeroCallSummaryText, value);
    }

    public string EventListSummaryText
    {
        get => eventListSummaryText;
        private set => SetProperty(ref eventListSummaryText, value);
    }

    public string ZeroFilterButtonText => showOnlyZeroCalls ? "显示完整清单" : "只看零调用";

    private void SourceFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && selectedSource != id)
        {
            selectedSource = id;
            ApplyAnalytics($"来源已切换到 {CurrentSourceLabel()}。");
        }
    }

    private void RangeFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && selectedRange != id)
        {
            selectedRange = id;
            ApplyAnalytics($"时间范围已切换到 {CurrentRangeLabel()}。");
        }
    }

    private void LensFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && selectedLens != id)
        {
            selectedLens = id;
            ApplyAnalytics($"调用排行维度已切换为 {CurrentLensLabel()}。");
        }
    }

    private void RescanButton_Click(object sender, RoutedEventArgs e)
    {
        rescanSerial++;
        lastScanTime = DateTime.Now;
        callAnalyticsStatus = featureScanner.Scan(AppSectionId.CallAnalytics);
        allEvents = LoadLocalEvents(appPaths, callAnalyticsStatus, lastScanTime);
        inventoryCatalog = CreateInventoryCatalog(appPaths, callAnalyticsStatus);
        ApplyAnalytics(allEvents.Count == 0
            ? $"重新扫描完成：本机未发现数据；扫描日志目录 {appPaths.LogsDirectory} 后等待导入。"
            : $"重新扫描完成：{lastScanTime:HH:mm:ss} 已刷新 {allEvents.Count} 条本机调用事件。");
    }

    private void ZeroFilterButton_Click(object sender, RoutedEventArgs e)
    {
        showOnlyZeroCalls = !showOnlyZeroCalls;
        OnPropertyChanged(nameof(ZeroFilterButtonText));
        ApplyAnalytics(showOnlyZeroCalls ? "零调用检测已聚焦可清理候选。" : "零调用检测已恢复完整清单。");
    }

    private void ClearAllFiltersButton_Click(object sender, RoutedEventArgs e)
    {
        selectedSource = AllId;
        selectedRange = MonthRangeId;
        selectedLens = McpLensId;
        showOnlyZeroCalls = false;
        eventSearchText = string.Empty;
        if (EventSearchBox is not null)
        {
            EventSearchBox.Text = string.Empty;
        }

        OnPropertyChanged(nameof(ZeroFilterButtonText));
        ApplyAnalytics("已恢复为全部来源、本月范围和 MCP 调用排行。");
    }

    private void RankingButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            highlightedRankingId = id;
            ApplyAnalytics("排行高亮已更新；明细事件保留当前过滤口径。");
        }
    }

    private void EventSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        eventSearchText = EventSearchBox.Text.Trim();
        ApplyAnalytics();
    }

    private void ApplyEventFilterButton_Click(object sender, RoutedEventArgs e)
    {
        eventSearchText = EventSearchBox.Text.Trim();
        ApplyAnalytics(string.IsNullOrWhiteSpace(eventSearchText)
            ? "明细事件显示当前范围内的全部记录。"
            : $"明细事件已按“{eventSearchText}”过滤。");
    }

    private void ClearEventFilterButton_Click(object sender, RoutedEventArgs e)
    {
        eventSearchText = string.Empty;
        EventSearchBox.Text = string.Empty;
        ApplyAnalytics("明细事件关键词已清空。");
    }

    private void ApplyAnalytics(string? message = null)
    {
        var rangeEvents = allEvents.Where(eventItem => MatchesRange(eventItem, selectedRange)).ToList();
        var scopedEvents = rangeEvents.Where(MatchesSelectedSource).ToList();
        var visibleEvents = scopedEvents.Where(MatchesEventSearch).OrderByDescending(item => item.Timestamp).ToList();

        RebuildSourceOptions(rangeEvents);
        RebuildRangeOptions();
        RebuildLensOptions(scopedEvents);
        RebuildKpis(scopedEvents);
        RebuildTrend(scopedEvents);
        RebuildRankings(scopedEvents);
        RebuildZeroCalls(scopedEvents);
        RebuildEvents(visibleEvents);
        RebuildSourceStatuses(rangeEvents);

        TrendSubtitle = $"{CurrentRangeLabel()} · {CurrentSourceLabel()} · 按本地日期聚合";
        TrendTotalText = $"{scopedEvents.Sum(item => item.Count):N0} 次";
        EventListSummaryText = string.IsNullOrWhiteSpace(eventSearchText)
            ? $"显示 {VisibleEvents.Count} 条调用事件。"
            : $"关键词“{eventSearchText}”匹配 {VisibleEvents.Count} 条调用事件。";
        StatusMessage = message ?? (allEvents.Count == 0
            ? $"本机未发现数据；扫描日志目录 {appPaths.LogsDirectory} 和归档目录 {appPaths.UsageArchiveDirectory} 后等待导入。"
            : $"当前显示 {CurrentSourceLabel()} / {CurrentRangeLabel()}：{scopedEvents.Sum(item => item.Count):N0} 次调用。");

        OnPropertyChanged(nameof(ScanSummaryText));
        OnPropertyChanged(nameof(LastScanText));
    }

    private void RebuildSourceOptions(IReadOnlyCollection<CallAnalyticsEventRecord> rangeEvents)
    {
        var options = new[]
        {
            CallAnalyticsFilterOption.Create(AllId, "全部", rangeEvents.Sum(item => item.Count), "\uE8B7", selectedSource == AllId, CallAnalyticsBrushes.Indigo),
            CallAnalyticsFilterOption.Create(ClaudeId, "Claude Code", rangeEvents.Where(item => item.SourceId == ClaudeId).Sum(item => item.Count), "\uE7F8", selectedSource == ClaudeId, CallAnalyticsBrushes.Orange),
            CallAnalyticsFilterOption.Create(CodexId, "Codex", rangeEvents.Where(item => item.SourceId == CodexId).Sum(item => item.Count), "\uE943", selectedSource == CodexId, CallAnalyticsBrushes.Green),
            CallAnalyticsFilterOption.Create(OpenCodeId, "OpenCode", rangeEvents.Where(item => item.SourceId == OpenCodeId).Sum(item => item.Count), "\uE756", selectedSource == OpenCodeId, CallAnalyticsBrushes.Blue)
        };

        ReplaceCollection(SourceOptions, options);
    }

    private void RebuildRangeOptions()
    {
        var sourceEvents = allEvents.Where(MatchesSelectedSource).ToList();
        var options = new[]
        {
            CallAnalyticsFilterOption.Create(TodayRangeId, "今日", sourceEvents.Where(item => MatchesRange(item, TodayRangeId)).Sum(item => item.Count), string.Empty, selectedRange == TodayRangeId, CallAnalyticsBrushes.Blue),
            CallAnalyticsFilterOption.Create(WeekRangeId, "本周", sourceEvents.Where(item => MatchesRange(item, WeekRangeId)).Sum(item => item.Count), string.Empty, selectedRange == WeekRangeId, CallAnalyticsBrushes.Blue),
            CallAnalyticsFilterOption.Create(MonthRangeId, "本月", sourceEvents.Where(item => MatchesRange(item, MonthRangeId)).Sum(item => item.Count), string.Empty, selectedRange == MonthRangeId, CallAnalyticsBrushes.Blue),
            CallAnalyticsFilterOption.Create(AllId, "全部", sourceEvents.Where(item => MatchesRange(item, AllId)).Sum(item => item.Count), string.Empty, selectedRange == AllId, CallAnalyticsBrushes.Blue)
        };

        ReplaceCollection(RangeOptions, options);
    }

    private void RebuildLensOptions(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents)
    {
        var options = new[]
        {
            CallAnalyticsFilterOption.Create(McpLensId, "MCP", scopedEvents.Where(item => item.CategoryId == McpLensId).Sum(item => item.Count), string.Empty, selectedLens == McpLensId, CallAnalyticsBrushes.Purple),
            CallAnalyticsFilterOption.Create(SkillLensId, "技能", scopedEvents.Where(item => item.CategoryId == SkillLensId).Sum(item => item.Count), string.Empty, selectedLens == SkillLensId, CallAnalyticsBrushes.Pink),
            CallAnalyticsFilterOption.Create(ToolLensId, "工具", scopedEvents.Where(item => item.CategoryId == ToolLensId).Sum(item => item.Count), string.Empty, selectedLens == ToolLensId, CallAnalyticsBrushes.Cyan)
        };

        ReplaceCollection(LensOptions, options);
    }

    private void RebuildKpis(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents)
    {
        var total = scopedEvents.Sum(item => item.Count);
        var mcp = scopedEvents.Where(item => item.CategoryId == McpLensId).Sum(item => item.Count);
        var skills = scopedEvents.Where(item => item.CategoryId == SkillLensId).Sum(item => item.Count);
        var tools = scopedEvents.Where(item => item.CategoryId == ToolLensId).Sum(item => item.Count);
        var modelCount = scopedEvents.Select(item => item.ModelName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var accountCount = scopedEvents.Select(item => item.AccountName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var zeroCount = BuildInventory(scopedEvents, false).Count(item => !item.IsUsed);

        var items = new[]
        {
            CallAnalyticsKpiItem.Create("总调用", total.ToString("N0"), $"{scopedEvents.Count} 条事件", "\uE9D9", CallAnalyticsBrushes.Indigo),
            CallAnalyticsKpiItem.Create("MCP 调用", mcp.ToString("N0"), "按 server/tool 归并", "\uE77B", CallAnalyticsBrushes.Purple),
            CallAnalyticsKpiItem.Create("技能调用", skills.ToString("N0"), "按 skill 名称归并", "\uECAD", CallAnalyticsBrushes.Pink),
            CallAnalyticsKpiItem.Create("工具调用", tools.ToString("N0"), "内置和网络工具", "\uE756", CallAnalyticsBrushes.Cyan),
            CallAnalyticsKpiItem.Create("活跃模型", modelCount.ToString("N0"), $"{accountCount} 个账号参与", "\uE8D4", CallAnalyticsBrushes.Green),
            CallAnalyticsKpiItem.Create("零调用项", zeroCount.ToString("N0"), "安装但未被调用", "\uEA3A", CallAnalyticsBrushes.Orange)
        };

        ReplaceCollection(KpiItems, items);
    }

    private void RebuildTrend(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents)
    {
        var points = scopedEvents
            .GroupBy(item => item.Timestamp.Date)
            .OrderBy(group => group.Key)
            .Select(group => new { Day = group.Key, Count = group.Sum(item => item.Count) })
            .ToList();

        if (points.Count == 0)
        {
            ReplaceCollection(TrendPoints, []);
            return;
        }

        var maxCount = Math.Max(points.Max(item => item.Count), 1);
        var trendPoints = points.Select(item =>
        {
            var height = Math.Max(8, Math.Round(88d * item.Count / maxCount));
            return new CallAnalyticsTrendPoint(
                item.Day.ToString("MM-dd"),
                item.Count,
                height,
                item.Count == maxCount ? CallAnalyticsBrushes.Indigo : CallAnalyticsBrushes.WithOpacity(CallAnalyticsBrushes.Indigo, 0.62));
        });

        ReplaceCollection(TrendPoints, trendPoints);
    }

    private void RebuildRankings(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents)
    {
        var modelGroups = scopedEvents
            .GroupBy(item => item.ModelName, StringComparer.OrdinalIgnoreCase)
            .Select(group => new CallAnalyticsRankAggregate(
                $"model:{group.Key}",
                group.Key,
                $"{group.Select(item => item.AccountName).Distinct(StringComparer.OrdinalIgnoreCase).Count()} 个账号 · {FormatRate(group.Average(item => item.SuccessRate))}",
                group.Sum(item => item.Count),
                group.Select(item => item.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item).ToList(),
                group.Average(item => item.SuccessRate),
                group.Average(item => item.DurationMs),
                CallAnalyticsBrushes.Green))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Title)
            .Take(5)
            .ToList();

        var accountGroups = scopedEvents
            .GroupBy(item => item.AccountName, StringComparer.OrdinalIgnoreCase)
            .Select(group => new CallAnalyticsRankAggregate(
                $"account:{group.Key}",
                group.Key,
                $"{group.Select(item => item.SourceName).First()} · {group.Select(item => item.ModelName).Distinct(StringComparer.OrdinalIgnoreCase).Count()} 个模型",
                group.Sum(item => item.Count),
                group.Select(item => item.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item).ToList(),
                group.Average(item => item.SuccessRate),
                group.Average(item => item.DurationMs),
                SourceBrush(group.Select(item => item.SourceId).First())))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Title)
            .Take(5)
            .ToList();

        var invocationGroups = BuildInvocationRankings(scopedEvents).Take(8).ToList();

        if (string.IsNullOrWhiteSpace(highlightedRankingId) ||
            !modelGroups.Concat(accountGroups).Concat(invocationGroups).Any(item => item.Id == highlightedRankingId))
        {
            highlightedRankingId = modelGroups.FirstOrDefault()?.Id
                ?? accountGroups.FirstOrDefault()?.Id
                ?? invocationGroups.FirstOrDefault()?.Id
                ?? string.Empty;
        }

        ReplaceCollection(ModelRankings, ToRankingItems(modelGroups));
        ReplaceCollection(AccountRankings, ToRankingItems(accountGroups));
        ReplaceCollection(InvocationRankings, ToRankingItems(invocationGroups));

        ModelRankingSummary = $"{modelGroups.Count} 个模型";
        AccountRankingSummary = $"{accountGroups.Count} 个账号";
        InvocationRankingSubtitle = selectedLens switch
        {
            SkillLensId => "按 skill 名称聚合，点击行可高亮追踪。",
            ToolLensId => "按内置 / 网络工具聚合，点击行可高亮追踪。",
            _ => "按 MCP server 折叠统计，明细事件保留具体 tool。"
        };
    }

    private IReadOnlyList<CallAnalyticsRankAggregate> BuildInvocationRankings(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents)
    {
        return scopedEvents
            .Where(item => item.CategoryId == selectedLens)
            .GroupBy(item => InvocationKey(item), StringComparer.OrdinalIgnoreCase)
            .Select(group => new CallAnalyticsRankAggregate(
                $"invoke:{selectedLens}:{group.Key}",
                group.Key,
                selectedLens == McpLensId
                    ? $"{group.Select(item => item.TargetName).Distinct(StringComparer.OrdinalIgnoreCase).Count()} 个 tool"
                    : $"{group.Select(item => item.ModelName).Distinct(StringComparer.OrdinalIgnoreCase).Count()} 个模型",
                group.Sum(item => item.Count),
                group.Select(item => item.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item).ToList(),
                group.Average(item => item.SuccessRate),
                group.Average(item => item.DurationMs),
                selectedLens switch
                {
                    SkillLensId => CallAnalyticsBrushes.Pink,
                    ToolLensId => CallAnalyticsBrushes.Cyan,
                    _ => CallAnalyticsBrushes.Purple
                }))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Title)
            .ToList();
    }

    private IEnumerable<CallAnalyticsRankingItem> ToRankingItems(IReadOnlyList<CallAnalyticsRankAggregate> groups)
    {
        var max = Math.Max(groups.Select(item => item.Count).DefaultIfEmpty(1).Max(), 1);
        return groups.Select((item, index) => CallAnalyticsRankingItem.Create(
            item.Id,
            $"#{index + 1}",
            item.Title,
            item.Subtitle,
            item.Count,
            item.Count * 100d / max,
            item.AccentBrush,
            item.Id == highlightedRankingId,
            string.Join("、", item.Sources),
            $"{FormatRate(item.SuccessRate)} · {FormatDuration(item.DurationMs)}"));
    }

    private void RebuildZeroCalls(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents)
    {
        var inventory = BuildInventory(scopedEvents, showOnlyZeroCalls);
        ReplaceCollection(ZeroCallItems, inventory);

        var allInventory = BuildInventory(scopedEvents, false);
        var usedCount = allInventory.Count(item => item.IsUsed);
        var zeroCount = allInventory.Count - usedCount;
        ZeroCallSummaryText = showOnlyZeroCalls
            ? $"当前仅显示 {zeroCount} 个可清理候选；切回完整清单可查看已调用项。"
            : $"已用 {usedCount} / 共 {allInventory.Count} · {zeroCount} 个安装项在当前范围内未调用。";
    }

    private IReadOnlyList<CallAnalyticsInventoryStatus> BuildInventory(IReadOnlyCollection<CallAnalyticsEventRecord> scopedEvents, bool zeroOnly)
    {
        var visibleCatalog = inventoryCatalog
            .Where(item => selectedSource == AllId || item.SourceId == selectedSource)
            .ToList();

        var rows = visibleCatalog
            .Select(item =>
            {
                var count = scopedEvents
                    .Where(eventItem => eventItem.CategoryId == item.CategoryId)
                    .Where(eventItem => item.CategoryId == McpLensId
                        ? ServerName(eventItem.TargetName).Equals(item.Name, StringComparison.OrdinalIgnoreCase)
                        : eventItem.TargetName.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
                    .Sum(eventItem => eventItem.Count);

                return CallAnalyticsInventoryStatus.Create(item, count);
            })
            .Where(item => !zeroOnly || !item.IsUsed)
            .OrderByDescending(item => item.IsUsed)
            .ThenByDescending(item => item.Count)
            .ThenBy(item => item.Name)
            .ToList();

        return rows;
    }

    private void RebuildEvents(IReadOnlyList<CallAnalyticsEventRecord> events)
    {
        var rows = events
            .Select(item => new CallAnalyticsEventRow(item))
            .ToList();

        ReplaceCollection(VisibleEvents, rows);
    }

    private void RebuildSourceStatuses(IReadOnlyCollection<CallAnalyticsEventRecord> rangeEvents)
    {
        var statuses = new[]
        {
            CallAnalyticsSourceStatus.Create("Claude Code", SourceStatusDetail(ClaudeId, rangeEvents), rangeEvents.Where(item => item.SourceId == ClaudeId).Sum(item => item.Count), CallAnalyticsBrushes.Orange),
            CallAnalyticsSourceStatus.Create("Codex", SourceStatusDetail(CodexId, rangeEvents), rangeEvents.Where(item => item.SourceId == CodexId).Sum(item => item.Count), CallAnalyticsBrushes.Green),
            CallAnalyticsSourceStatus.Create("OpenCode", SourceStatusDetail(OpenCodeId, rangeEvents), rangeEvents.Where(item => item.SourceId == OpenCodeId).Sum(item => item.Count), CallAnalyticsBrushes.Blue)
        };

        ReplaceCollection(SourceStatuses, statuses);
    }

    private string SourceStatusDetail(string sourceId, IReadOnlyCollection<CallAnalyticsEventRecord> rangeEvents)
    {
        var path = sourceId switch
        {
            ClaudeId => appPaths.ClaudeDirectory,
            CodexId => appPaths.CodexDirectory,
            OpenCodeId => appPaths.OpenCodeConfigDirectory,
            _ => appPaths.LogsDirectory
        };
        var parsedCount = rangeEvents.Count(item => item.SourceId == sourceId);
        var pathState = Directory.Exists(path) ? "已找到来源目录" : "未找到来源目录";
        return parsedCount > 0
            ? $"扫描日志目录 · {parsedCount} 条本机事件"
            : $"扫描日志目录 · {pathState}";
    }

    private bool MatchesSelectedSource(CallAnalyticsEventRecord eventItem)
    {
        return selectedSource == AllId || eventItem.SourceId == selectedSource;
    }

    private bool MatchesEventSearch(CallAnalyticsEventRecord eventItem)
    {
        if (string.IsNullOrWhiteSpace(eventSearchText))
        {
            return true;
        }

        return eventItem.SourceName.Contains(eventSearchText, StringComparison.OrdinalIgnoreCase)
            || eventItem.AccountName.Contains(eventSearchText, StringComparison.OrdinalIgnoreCase)
            || eventItem.ModelName.Contains(eventSearchText, StringComparison.OrdinalIgnoreCase)
            || eventItem.TargetName.Contains(eventSearchText, StringComparison.OrdinalIgnoreCase)
            || eventItem.CategoryText.Contains(eventSearchText, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesRange(CallAnalyticsEventRecord eventItem, string rangeId)
    {
        var today = DateTime.Today;
        var date = eventItem.Timestamp.Date;
        return rangeId switch
        {
            TodayRangeId => date == today,
            WeekRangeId => date >= StartOfWeek(today),
            MonthRangeId => date >= new DateTime(today.Year, today.Month, 1),
            _ => true
        };
    }

    private static DateTime StartOfWeek(DateTime today)
    {
        var offset = ((int)today.DayOfWeek + 6) % 7;
        return today.AddDays(-offset);
    }

    private string CurrentSourceLabel()
    {
        return selectedSource switch
        {
            ClaudeId => "Claude Code",
            CodexId => "Codex",
            OpenCodeId => "OpenCode",
            _ => "全部来源"
        };
    }

    private string CurrentRangeLabel()
    {
        return selectedRange switch
        {
            TodayRangeId => "今日",
            WeekRangeId => "本周",
            MonthRangeId => "本月",
            _ => "全部历史"
        };
    }

    private string CurrentLensLabel()
    {
        return selectedLens switch
        {
            SkillLensId => "技能",
            ToolLensId => "工具",
            _ => "MCP"
        };
    }

    private static string InvocationKey(CallAnalyticsEventRecord item)
    {
        return item.CategoryId == McpLensId ? ServerName(item.TargetName) : item.TargetName;
    }

    private static string ServerName(string targetName)
    {
        var index = targetName.IndexOf('/', StringComparison.Ordinal);
        return index > 0 ? targetName[..index] : targetName;
    }

    private static SolidColorBrush SourceBrush(string sourceId)
    {
        return sourceId switch
        {
            ClaudeId => CallAnalyticsBrushes.Orange,
            CodexId => CallAnalyticsBrushes.Green,
            OpenCodeId => CallAnalyticsBrushes.Blue,
            _ => CallAnalyticsBrushes.Indigo
        };
    }

    private static string FormatRate(double rate)
    {
        return $"{rate * 100:0}%";
    }

    private static string FormatDuration(double milliseconds)
    {
        return milliseconds >= 1000 ? $"{milliseconds / 1000:0.0}s" : $"{milliseconds:0}ms";
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> collection, IEnumerable<T> items)
    {
        collection.Clear();
        foreach (var item in items)
        {
            collection.Add(item);
        }
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static List<CallAnalyticsEventRecord> LoadLocalEvents(
        WindowsAppPaths paths,
        WindowsFeatureStatus status,
        DateTime now)
    {
        if (!status.PathChecks.Any(check => check.Exists))
        {
            return [];
        }

        var events = new List<CallAnalyticsEventRecord>();
        foreach (var file in EnumerateCandidateFiles(paths.LogsDirectory, paths.UsageArchiveDirectory))
        {
            events.AddRange(ReadEventFile(file, now));
        }

        return events
            .Where(item => item.Count > 0)
            .GroupBy(item => new
            {
                Date = item.Timestamp.Date,
                item.SourceId,
                item.SourceName,
                item.AccountName,
                item.ModelName,
                item.CategoryId,
                item.CategoryText,
                item.TargetName
            })
            .Select(group => new CallAnalyticsEventRecord(
                group.Max(item => item.Timestamp),
                group.Key.SourceId,
                group.Key.SourceName,
                group.Key.AccountName,
                group.Key.ModelName,
                group.Key.CategoryId,
                group.Key.CategoryText,
                group.Key.TargetName,
                group.Sum(item => item.Count),
                group.Average(item => item.SuccessRate),
                group.Average(item => item.DurationMs)))
            .OrderByDescending(item => item.Timestamp)
            .ToList();
    }

    private static IReadOnlyList<CallAnalyticsInventoryCatalogItem> CreateInventoryCatalog(
        WindowsAppPaths paths,
        WindowsFeatureStatus status)
    {
        if (!status.PathChecks.Any(check => check.Exists))
        {
            return [];
        }

        var items = new List<CallAnalyticsInventoryCatalogItem>();
        foreach (var check in status.PathChecks.Where(check => check.Exists))
        {
            var sourceId = GuessSourceId(check.Path);
            items.Add(new CallAnalyticsInventoryCatalogItem(
                ToolLensId,
                "本机路径",
                check.Label,
                sourceId,
                SourceNameFor(sourceId)));
        }

        foreach (var file in EnumerateCandidateFiles(paths.LogsDirectory, paths.UsageArchiveDirectory).Take(80))
        {
            var sourceId = GuessSourceId(file.FullName);
            var categoryId = GuessCategoryId(file.FullName);
            items.Add(new CallAnalyticsInventoryCatalogItem(
                categoryId,
                CategoryTextFor(categoryId),
                Path.GetFileNameWithoutExtension(file.Name),
                sourceId,
                SourceNameFor(sourceId)));
        }

        return items
            .GroupBy(item => $"{item.CategoryId}:{item.SourceId}:{item.Name}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(item => item.SourceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.CategoryText, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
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
                    .Where(path => IsCandidateExtension(Path.GetExtension(path)))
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

    private static bool IsCandidateExtension(string extension) =>
        extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".log", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<CallAnalyticsEventRecord> ReadEventFile(FileInfo file, DateTime now)
    {
        if (!file.Exists || file.Length > 2_000_000)
        {
            yield break;
        }

        if (file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var item in ReadJsonEventFile(file, now))
            {
                yield return item;
            }

            yield break;
        }

        if (file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var item in ReadJsonLineEvents(file, now))
            {
                yield return item;
            }

            yield break;
        }

        foreach (var item in ReadTextEvents(file, now))
        {
            yield return item;
        }
    }

    private static IEnumerable<CallAnalyticsEventRecord> ReadJsonEventFile(FileInfo file, DateTime now)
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
            foreach (var item in ReadJsonEvents(document.RootElement, file, now))
            {
                yield return item;
            }
        }
    }

    private static IEnumerable<CallAnalyticsEventRecord> ReadJsonLineEvents(FileInfo file, DateTime now)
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
                foreach (var item in ReadJsonEvents(document.RootElement, file, now))
                {
                    yield return item;
                }
            }
        }
    }

    private static IEnumerable<CallAnalyticsEventRecord> ReadJsonEvents(JsonElement element, FileInfo file, DateTime now)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var nested in ReadJsonEvents(item, file, now))
                {
                    yield return nested;
                }
            }

            yield break;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (TryBuildJsonEvent(element, file, now, out var current))
        {
            yield return current;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                foreach (var nested in ReadJsonEvents(property.Value, file, now))
                {
                    yield return nested;
                }
            }
        }
    }

    private static bool TryBuildJsonEvent(JsonElement element, FileInfo file, DateTime now, out CallAnalyticsEventRecord record)
    {
        var count = FindInt(element, "count", "calls", "requests", "requestCount", "invocations", "eventCount");
        var model = FirstNonEmpty(FindString(element, "model", "modelName", "model_name", "deployment", "engine"), "本机模型");
        var target = FirstNonEmpty(FindString(element, "target", "targetName", "tool", "toolName", "mcpServer", "server", "skill", "operation", "endpoint"), Path.GetFileNameWithoutExtension(file.Name));
        var hasUsageSignal = count > 0
            || FindInt(element, "tokens", "totalTokens", "total_tokens", "inputTokens", "outputTokens") > 0
            || FindDouble(element, "cost", "costUsd", "amountUsd") > 0;

        if (!hasUsageSignal && string.IsNullOrWhiteSpace(FindString(element, "timestamp", "createdAt", "created_at", "date")))
        {
            record = default!;
            return false;
        }

        var sourceHint = FirstNonEmpty(FindString(element, "source", "sourceId", "provider", "providerId", "app"), file.FullName);
        var sourceId = GuessSourceId(sourceHint);
        var categoryHint = FirstNonEmpty(FindString(element, "category", "categoryId", "type", "kind"), target, file.FullName);
        var categoryId = GuessCategoryId(categoryHint);
        var successRate = FindSuccessRate(element, count);
        var durationMs = FindDurationMs(element);
        var timestamp = FindDate(element) ?? SafeLocalWriteTime(file, now);

        record = new CallAnalyticsEventRecord(
            timestamp,
            sourceId,
            SourceNameFor(sourceId),
            SanitizeLabel(FirstNonEmpty(FindString(element, "account", "accountName", "profile", "workspace", "user"), AccountNameFor(file))),
            SanitizeLabel(model),
            categoryId,
            CategoryTextFor(categoryId),
            SanitizeLabel(target),
            Math.Max(count, 1),
            successRate,
            durationMs);
        return true;
    }

    private static IEnumerable<CallAnalyticsEventRecord> ReadTextEvents(FileInfo file, DateTime now)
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

        foreach (var line in lines)
        {
            if (!ContainsCallSignal(line))
            {
                continue;
            }

            var sourceId = GuessSourceId($"{file.FullName} {line}");
            var categoryId = GuessCategoryId(line);
            var target = MatchText(line, @"(?i)\b(?:target|tool|toolName|skill|server|endpoint|operation)\b\D{0,10}([A-Za-z0-9._:/@+-]+)")
                ?? Path.GetFileNameWithoutExtension(file.Name);
            var model = MatchText(line, @"(?i)\b(?:model|modelName|model_name)\b\D{0,10}([A-Za-z0-9._:/+-]+)")
                ?? "本机模型";
            var account = MatchText(line, @"(?i)\b(?:account|profile|workspace|user)\b\D{0,10}([A-Za-z0-9._:/@+-]+)")
                ?? AccountNameFor(file);
            var count = MatchInt(line, @"(?i)\b(?:count|calls|requests|requestCount|invocations)\b\D{0,12}([0-9][0-9,]*)");
            var durationMs = MatchDouble(line, @"(?i)\b(?:durationMs|duration_ms|latencyMs|latency_ms|elapsedMs|elapsed_ms)\b\D{0,12}([0-9]+(?:\.[0-9]+)?)");
            var timestamp = MatchDate(line) ?? SafeLocalWriteTime(file, now);

            yield return new CallAnalyticsEventRecord(
                timestamp,
                sourceId,
                SourceNameFor(sourceId),
                SanitizeLabel(account),
                SanitizeLabel(model),
                categoryId,
                CategoryTextFor(categoryId),
                SanitizeLabel(target),
                Math.Max(count, 1),
                line.Contains("fail", StringComparison.OrdinalIgnoreCase) || line.Contains("error", StringComparison.OrdinalIgnoreCase) ? 0 : 1,
                durationMs);
        }
    }

    private static bool ContainsCallSignal(string text) =>
        Regex.IsMatch(text, @"(?i)\b(mcp|tool|skill|model|tokens?|cost|call|request|duration|latency|success|fail|error)\b");

    private static int FindInt(JsonElement element, params string[] names)
    {
        foreach (var property in EnumerateJsonProperties(element))
        {
            if (!names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var value))
            {
                return Math.Max(value, 0);
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                int.TryParse(property.Value.GetString()?.Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out value))
            {
                return Math.Max(value, 0);
            }
        }

        return 0;
    }

    private static double FindDouble(JsonElement element, params string[] names)
    {
        foreach (var property in EnumerateJsonProperties(element))
        {
            if (!names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDouble(out var value))
            {
                return Math.Max(value, 0);
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                double.TryParse(property.Value.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
            {
                return Math.Max(value, 0);
            }
        }

        return 0;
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

    private static double FindSuccessRate(JsonElement element, int count)
    {
        var explicitRate = FindDouble(element, "successRate", "success_rate");
        if (explicitRate > 0)
        {
            return explicitRate > 1 ? Math.Clamp(explicitRate / 100, 0, 1) : Math.Clamp(explicitRate, 0, 1);
        }

        var successes = FindInt(element, "success", "successes", "successCount");
        var failures = FindInt(element, "failure", "failures", "failed", "errorCount");
        var denominator = successes + failures;
        return denominator > 0
            ? Math.Clamp(successes / (double)denominator, 0, 1)
            : count > 0 ? 1 : 0;
    }

    private static double FindDurationMs(JsonElement element)
    {
        var milliseconds = FindDouble(element, "durationMs", "duration_ms", "latencyMs", "latency_ms", "elapsedMs", "elapsed_ms");
        if (milliseconds > 0)
        {
            return milliseconds;
        }

        var seconds = FindDouble(element, "durationSeconds", "duration_seconds", "latencySeconds", "latency_seconds");
        return seconds > 0 ? seconds * 1000 : 0;
    }

    private static DateTime? FindDate(JsonElement element)
    {
        var text = FindString(element, "timestamp", "createdAt", "created_at", "date", "time");
        return string.IsNullOrWhiteSpace(text) ? null : ParseDate(text);
    }

    private static int MatchInt(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success && int.TryParse(match.Groups[1].Value.Replace(",", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Max(value, 0)
            : 0;
    }

    private static double MatchDouble(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? Math.Max(value, 0)
            : 0;
    }

    private static string? MatchText(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static DateTime? MatchDate(string text)
    {
        var match = Regex.Match(text, @"\b\d{4}-\d{2}-\d{2}(?:[T ][0-9:.+-Z]+)?\b");
        return match.Success ? ParseDate(match.Value) : null;
    }

    private static DateTime? ParseDate(string text)
    {
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value)
            ? value.LocalDateTime
            : null;
    }

    private static DateTime SafeLocalWriteTime(FileInfo file, DateTime fallback)
    {
        try
        {
            return file.LastWriteTime;
        }
        catch (IOException)
        {
            return fallback;
        }
    }

    private static string AccountNameFor(FileInfo file)
    {
        return FirstNonEmpty(file.Directory?.Name, Path.GetFileNameWithoutExtension(file.Name), "本机日志");
    }

    private static string GuessSourceId(string hint)
    {
        if (hint.Contains("claude", StringComparison.OrdinalIgnoreCase))
        {
            return ClaudeId;
        }

        if (hint.Contains("opencode", StringComparison.OrdinalIgnoreCase))
        {
            return OpenCodeId;
        }

        return CodexId;
    }

    private static string SourceNameFor(string sourceId) => sourceId switch
    {
        ClaudeId => "Claude Code",
        OpenCodeId => "OpenCode",
        _ => "Codex"
    };

    private static string GuessCategoryId(string hint)
    {
        if (hint.Contains("skill", StringComparison.OrdinalIgnoreCase) || hint.Contains("技能", StringComparison.OrdinalIgnoreCase))
        {
            return SkillLensId;
        }

        if (hint.Contains("mcp", StringComparison.OrdinalIgnoreCase) || hint.Contains("server", StringComparison.OrdinalIgnoreCase))
        {
            return McpLensId;
        }

        return ToolLensId;
    }

    private static string CategoryTextFor(string categoryId) => categoryId switch
    {
        SkillLensId => "技能",
        McpLensId => "MCP",
        _ => "工具"
    };

    private static string SanitizeLabel(string value)
    {
        var text = value.Trim().Trim('"', '\'', ',', ';');
        return string.IsNullOrWhiteSpace(text) ? "本机记录" : text;
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
}

public sealed record CallAnalyticsEventRecord(
    DateTime Timestamp,
    string SourceId,
    string SourceName,
    string AccountName,
    string ModelName,
    string CategoryId,
    string CategoryText,
    string TargetName,
    int Count,
    double SuccessRate,
    double DurationMs);

public sealed record CallAnalyticsInventoryCatalogItem(
    string CategoryId,
    string CategoryText,
    string Name,
    string SourceId,
    string SourceName);

public sealed record CallAnalyticsRankAggregate(
    string Id,
    string Title,
    string Subtitle,
    int Count,
    IReadOnlyList<string> Sources,
    double SuccessRate,
    double DurationMs,
    SolidColorBrush AccentBrush);

public sealed class CallAnalyticsFilterOption
{
    public static CallAnalyticsFilterOption Create(string id, string label, int count, string iconGlyph, bool isSelected, SolidColorBrush accentBrush)
    {
        return new CallAnalyticsFilterOption
        {
            Id = id,
            Label = label,
            CountText = count.ToString("N0"),
            IconGlyph = iconGlyph,
            AccentBrush = accentBrush,
            BackgroundBrush = isSelected ? CallAnalyticsBrushes.WithOpacity(accentBrush, 0.18) : CallAnalyticsBrushes.NeutralBackground,
            BorderBrush = isSelected ? CallAnalyticsBrushes.WithOpacity(accentBrush, 0.42) : CallAnalyticsBrushes.NeutralBorder,
            ForegroundBrush = isSelected ? accentBrush : CallAnalyticsBrushes.PrimaryText
        };
    }

    public string Id { get; private init; } = string.Empty;
    public string Label { get; private init; } = string.Empty;
    public string CountText { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = CallAnalyticsBrushes.Indigo;
    public SolidColorBrush BackgroundBrush { get; private init; } = CallAnalyticsBrushes.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = CallAnalyticsBrushes.NeutralBorder;
    public SolidColorBrush ForegroundBrush { get; private init; } = CallAnalyticsBrushes.PrimaryText;
}

public sealed class CallAnalyticsKpiItem
{
    public static CallAnalyticsKpiItem Create(string label, string value, string detail, string iconGlyph, SolidColorBrush accentBrush)
    {
        return new CallAnalyticsKpiItem
        {
            Label = label,
            Value = value,
            Detail = detail,
            IconGlyph = iconGlyph,
            AccentBrush = accentBrush,
            BorderBrush = CallAnalyticsBrushes.WithOpacity(accentBrush, 0.24)
        };
    }

    public string Label { get; private init; } = string.Empty;
    public string Value { get; private init; } = string.Empty;
    public string Detail { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = CallAnalyticsBrushes.Indigo;
    public SolidColorBrush BorderBrush { get; private init; } = CallAnalyticsBrushes.NeutralBorder;
}

public sealed class CallAnalyticsTrendPoint
{
    public CallAnalyticsTrendPoint(string dayLabel, int count, double barHeight, SolidColorBrush accentBrush)
    {
        DayLabel = dayLabel;
        Count = count;
        BarHeight = barHeight;
        AccentBrush = accentBrush;
    }

    public string DayLabel { get; }
    public int Count { get; }
    public double BarHeight { get; }
    public SolidColorBrush AccentBrush { get; }
    public string ToolTip => $"{DayLabel}: {Count:N0} 次调用";
}

public sealed class CallAnalyticsRankingItem
{
    public static CallAnalyticsRankingItem Create(
        string id,
        string rankText,
        string title,
        string subtitle,
        int count,
        double percent,
        SolidColorBrush accentBrush,
        bool isHighlighted,
        string sourceSummary,
        string metricText)
    {
        return new CallAnalyticsRankingItem
        {
            Id = id,
            RankText = rankText,
            Title = title,
            Subtitle = subtitle,
            Count = count,
            CountText = count.ToString("N0"),
            Percent = percent,
            PercentText = $"{percent:0}%",
            AccentBrush = accentBrush,
            TrackBrush = CallAnalyticsBrushes.WithOpacity(accentBrush, 0.12),
            BackgroundBrush = isHighlighted ? CallAnalyticsBrushes.WithOpacity(accentBrush, 0.14) : CallAnalyticsBrushes.Transparent,
            BorderBrush = isHighlighted ? CallAnalyticsBrushes.WithOpacity(accentBrush, 0.52) : CallAnalyticsBrushes.NeutralBorder,
            SourceSummary = sourceSummary,
            MetricText = metricText
        };
    }

    public string Id { get; private init; } = string.Empty;
    public string RankText { get; private init; } = string.Empty;
    public string Title { get; private init; } = string.Empty;
    public string Subtitle { get; private init; } = string.Empty;
    public int Count { get; private init; }
    public string CountText { get; private init; } = string.Empty;
    public double Percent { get; private init; }
    public string PercentText { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = CallAnalyticsBrushes.Indigo;
    public SolidColorBrush TrackBrush { get; private init; } = CallAnalyticsBrushes.NeutralBackground;
    public SolidColorBrush BackgroundBrush { get; private init; } = CallAnalyticsBrushes.Transparent;
    public SolidColorBrush BorderBrush { get; private init; } = CallAnalyticsBrushes.NeutralBorder;
    public string SourceSummary { get; private init; } = string.Empty;
    public string MetricText { get; private init; } = string.Empty;
}

public sealed class CallAnalyticsInventoryStatus
{
    public static CallAnalyticsInventoryStatus Create(CallAnalyticsInventoryCatalogItem item, int count)
    {
        var used = count > 0;
        var brush = used ? CallAnalyticsBrushes.Green : CallAnalyticsBrushes.Orange;
        return new CallAnalyticsInventoryStatus
        {
            CategoryId = item.CategoryId,
            CategoryText = item.CategoryText,
            Name = item.Name,
            SourceName = item.SourceName,
            Count = count,
            IsUsed = used,
            StatusText = used ? $"已调用 {count:N0} 次" : "当前范围内未调用",
            IconGlyph = used ? "\uE73E" : "\uEA3A",
            StatusBrush = brush,
            BackgroundBrush = CallAnalyticsBrushes.WithOpacity(brush, used ? 0.10 : 0.14),
            BorderBrush = CallAnalyticsBrushes.WithOpacity(brush, used ? 0.24 : 0.36)
        };
    }

    public string CategoryId { get; private init; } = string.Empty;
    public string CategoryText { get; private init; } = string.Empty;
    public string Name { get; private init; } = string.Empty;
    public string SourceName { get; private init; } = string.Empty;
    public int Count { get; private init; }
    public bool IsUsed { get; private init; }
    public string StatusText { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush StatusBrush { get; private init; } = CallAnalyticsBrushes.Green;
    public SolidColorBrush BackgroundBrush { get; private init; } = CallAnalyticsBrushes.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = CallAnalyticsBrushes.NeutralBorder;
}

public sealed class CallAnalyticsEventRow
{
    public CallAnalyticsEventRow(CallAnalyticsEventRecord item)
    {
        TimeText = item.Timestamp.ToString("MM-dd HH:mm");
        SourceName = item.SourceName;
        AccountName = item.AccountName;
        ModelName = item.ModelName;
        CategoryText = item.CategoryText;
        TargetName = item.TargetName;
        CountText = item.Count.ToString("N0");
        SuccessRateText = $"{item.SuccessRate * 100:0}%";
        DurationText = item.DurationMs >= 1000 ? $"{item.DurationMs / 1000:0.0}s" : $"{item.DurationMs:0}ms";
        SourceBrush = item.SourceId switch
        {
            "claude" => CallAnalyticsBrushes.Orange,
            "codex" => CallAnalyticsBrushes.Green,
            "opencode" => CallAnalyticsBrushes.Blue,
            _ => CallAnalyticsBrushes.Indigo
        };
        CategoryBrush = item.CategoryId switch
        {
            "skill" => CallAnalyticsBrushes.Pink,
            "tool" => CallAnalyticsBrushes.Cyan,
            _ => CallAnalyticsBrushes.Purple
        };
        CategoryBackgroundBrush = CallAnalyticsBrushes.WithOpacity(CategoryBrush, 0.12);
    }

    public string TimeText { get; }
    public string SourceName { get; }
    public string AccountName { get; }
    public string ModelName { get; }
    public string CategoryText { get; }
    public string TargetName { get; }
    public string CountText { get; }
    public string SuccessRateText { get; }
    public string DurationText { get; }
    public SolidColorBrush SourceBrush { get; }
    public SolidColorBrush CategoryBrush { get; }
    public SolidColorBrush CategoryBackgroundBrush { get; }
}

public sealed class CallAnalyticsSourceStatus
{
    public static CallAnalyticsSourceStatus Create(string sourceName, string detailText, int count, SolidColorBrush accentBrush)
    {
        return new CallAnalyticsSourceStatus
        {
            SourceName = sourceName,
            DetailText = detailText,
            SummaryText = $"{count:N0} 次调用",
            StatusBrush = count > 0 ? accentBrush : CallAnalyticsBrushes.Gray
        };
    }

    public string SourceName { get; private init; } = string.Empty;
    public string DetailText { get; private init; } = string.Empty;
    public string SummaryText { get; private init; } = string.Empty;
    public SolidColorBrush StatusBrush { get; private init; } = CallAnalyticsBrushes.Gray;
}

public static class CallAnalyticsBrushes
{
    public static SolidColorBrush Indigo { get; } = Create(94, 92, 230);
    public static SolidColorBrush Purple { get; } = Create(149, 89, 230);
    public static SolidColorBrush Pink { get; } = Create(214, 83, 154);
    public static SolidColorBrush Blue { get; } = Create(52, 120, 246);
    public static SolidColorBrush Cyan { get; } = Create(8, 156, 196);
    public static SolidColorBrush Green { get; } = Create(31, 166, 89);
    public static SolidColorBrush Orange { get; } = Create(221, 132, 34);
    public static SolidColorBrush Gray { get; } = Create(112, 118, 128);
    public static SolidColorBrush PrimaryText { get; } = Create(31, 28, 26);
    public static SolidColorBrush NeutralBackground { get; } = Create(254, 253, 251, 0.96);
    public static SolidColorBrush NeutralBorder { get; } = Create(31, 28, 26, 0.12);
    public static SolidColorBrush Transparent { get; } = Create(0, 0, 0, 0);

    public static SolidColorBrush WithOpacity(SolidColorBrush brush, double opacity)
    {
        var color = brush.Color;
        return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B));
    }

    public static SolidColorBrush Create(byte red, byte green, byte blue, double opacity = 1)
    {
        return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), red, green, blue));
    }
}
