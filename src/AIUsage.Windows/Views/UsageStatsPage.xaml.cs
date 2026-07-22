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

public sealed partial class UsageStatsPage : Page, INotifyPropertyChanged
{
    private readonly List<UsageStatsRecord> allRecords;
    private UsageStatsSourceFamily selectedSource = UsageStatsSourceFamily.All;
    private UsageStatsTrack selectedTrack = UsageStatsTrack.Combined;
    private UsageStatsViewRange selectedView = UsageStatsViewRange.TwentySixWeeks;
    private UsageStatsMetric selectedMetric = UsageStatsMetric.Cost;
    private string statusMessage = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<UsageStatsSelectorOption> SourceOptions { get; } = new();
    public ObservableCollection<UsageStatsSelectorOption> TrackOptions { get; } = new();
    public ObservableCollection<UsageStatsSelectorOption> ViewOptions { get; } = new();
    public ObservableCollection<UsageStatsSelectorOption> MetricOptions { get; } = new();
    public ObservableCollection<UsageStatsKpiCard> KpiCards { get; } = new();
    public ObservableCollection<UsageStatsHeatmapCell> HeatmapCells { get; } = new();
    public ObservableCollection<UsageStatsTrendItem> TrendItems { get; } = new();
    public ObservableCollection<UsageStatsDistributionItem> DistributionItems { get; } = new();
    public ObservableCollection<UsageStatsDetailRow> DetailRows { get; } = new();

    public string HeaderSubtitle => $"{SourceLabel(selectedSource)} · {ViewLabel(selectedView)} · {MetricLabel(EffectiveMetric)}";

    public string CurrentScopeText => EffectiveTrack == UsageStatsTrack.Combined
        ? $"{SourceLabel(selectedSource)} · 合计轨道"
        : $"{SourceLabel(selectedSource)} · {TrackLabel(EffectiveTrack)}";

    public string DataRangeText => $"{RangeStart:yyyy/MM/dd} - {DateTime.Today:yyyy/MM/dd}";

    public string HeatmapTitle => $"{ViewLabel(selectedView)}热力图";

    public string HeatmapSubtitle => $"按{MetricLabel(EffectiveMetric)}给每日格子着色，当前包含 {FilteredRecords.Count} 条本地记录。";

    public string HeatmapLegendText => EffectiveMetric == UsageStatsMetric.Cost ? "浅 → 深：费用" : "浅 → 深：令牌";

    public string TrendSubtitle => $"前 {TrendItems.Count} 个模型按{MetricLabel(EffectiveMetric)}排列，并与上一周期比较。";

    public string SortModeText => $"排序：{MetricLabel(EffectiveMetric)}";

    public string DistributionSubtitle => $"{ViewLabel(selectedView)}内的模型占比，来源为{SourceLabel(selectedSource)}。";

    public string DistributionTotalText => EffectiveMetric == UsageStatsMetric.Cost
        ? FormatCurrency(CurrentTotalValue)
        : FormatCompactNumber(CurrentTotalValue);

    public string DetailSubtitle => $"模型、来源、轨道、费用、令牌、占比和短趋势按当前控制台同步刷新。";

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public SolidColorBrush HeaderAccentBrush => AccentForSource(selectedSource);

    private UsageStatsTrack EffectiveTrack => selectedSource == UsageStatsSourceFamily.Codex
        ? selectedTrack
        : UsageStatsTrack.Combined;

    private UsageStatsMetric EffectiveMetric => EffectiveTrack == UsageStatsTrack.NonProxy
        ? UsageStatsMetric.Tokens
        : selectedMetric;

    private DateTime RangeStart => selectedView switch
    {
        UsageStatsViewRange.Week => DateTime.Today.AddDays(-6),
        UsageStatsViewRange.Month => new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1),
        _ => DateTime.Today.AddDays(-181)
    };

    private IReadOnlyList<UsageStatsRecord> FilteredRecords => allRecords
        .Where(record => record.Date.Date >= RangeStart.Date && record.Date.Date <= DateTime.Today)
        .Where(record => selectedSource == UsageStatsSourceFamily.All || record.Source == selectedSource)
        .Where(record => selectedSource != UsageStatsSourceFamily.Codex
            || selectedTrack == UsageStatsTrack.Combined
            || record.Track == selectedTrack)
        .ToList();

    private double CurrentTotalValue => EffectiveMetric == UsageStatsMetric.Cost
        ? FilteredRecords.Sum(record => record.Cost)
        : FilteredRecords.Sum(record => record.TotalTokens);

    public UsageStatsPage()
    {
        InitializeComponent();
        DataContext = this;

        var paths = WindowsAppPaths.Create();
        var scanner = new WindowsFeatureScanner(paths);
        var status = scanner.Scan(AppSectionId.UsageStats);
        allRecords = UsageStatsLocalRecordLoader.Load(paths, status);
        ApplySelection(allRecords.Count == 0
            ? $"本机未发现数据；扫描日志目录 {paths.LogsDirectory} 和归档目录 {paths.UsageArchiveDirectory} 后等待导入。"
            : $"已从本机日志和用量归档载入 {allRecords.Count} 条用量记录。");
    }

    private void SourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && TryParseSource(id, out var source))
        {
            selectedSource = source;
            ApplySelection($"来源已切换为 {SourceLabel(selectedSource)}。");
        }
    }

    private void TrackButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedSource != UsageStatsSourceFamily.Codex)
        {
            StatusMessage = "轨道仅在 Codex 来源下切换；综合、Claude、OpenCode 使用合计轨道。";
            return;
        }

        if (sender is FrameworkElement { Tag: string id } && TryParseTrack(id, out var track))
        {
            selectedTrack = track;
            ApplySelection($"轨道已切换为 {TrackLabel(EffectiveTrack)}。");
        }
    }

    private void ViewButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && TryParseView(id, out var view))
        {
            selectedView = view;
            ApplySelection($"视图已切换为 {ViewLabel(selectedView)}。");
        }
    }

    private void MetricButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && TryParseMetric(id, out var metric))
        {
            selectedMetric = metric;
            ApplySelection($"指标已切换为 {MetricLabel(EffectiveMetric)}，列表按该指标重新排序。");
        }
    }

    private void ApplySelection(string? message = null)
    {
        var records = FilteredRecords;
        RebuildSelectors();
        RebuildKpiCards(records);
        RebuildHeatmap(records);
        RebuildModelSections(records);

        StatusMessage = message ?? $"当前显示 {DetailRows.Count} 个模型，按{MetricLabel(EffectiveMetric)}降序排列。";
        RaiseViewProperties();
    }

    private void RebuildSelectors()
    {
        var sourceOptions = Enum.GetValues<UsageStatsSourceFamily>()
            .Select(source =>
            {
                var count = allRecords
                    .Where(record => record.Date.Date >= RangeStart.Date && record.Date.Date <= DateTime.Today)
                    .Count(record => source == UsageStatsSourceFamily.All || record.Source == source);
                return UsageStatsSelectorOption.Create(
                    SourceId(source),
                    SourceLabel(source),
                    $"{count} 条",
                    SourceGlyph(source),
                    source == selectedSource,
                    true,
                    AccentForSource(source),
                    SourceDescription(source));
            });

        ReplaceCollection(SourceOptions, sourceOptions);

        var isCodex = selectedSource == UsageStatsSourceFamily.Codex;
        var trackOptions = Enum.GetValues<UsageStatsTrack>()
            .Select(track =>
            {
                var count = allRecords
                    .Where(record => record.Date.Date >= RangeStart.Date && record.Date.Date <= DateTime.Today)
                    .Where(record => record.Source == UsageStatsSourceFamily.Codex)
                    .Count(record => track == UsageStatsTrack.Combined || record.Track == track);

                return UsageStatsSelectorOption.Create(
                    TrackId(track),
                    TrackLabel(track),
                    isCodex ? $"{count} 条" : "Codex",
                    TrackGlyph(track),
                    track == EffectiveTrack,
                    isCodex,
                    UsageStatsBrushes.Teal,
                    isCodex ? TrackDescription(track) : "综合、Claude、OpenCode 以合计轨道展示；Codex 可拆分代理与非代理。");
            });

        ReplaceCollection(TrackOptions, trackOptions);

        var viewOptions = Enum.GetValues<UsageStatsViewRange>()
            .Select(view =>
            {
                var days = view == UsageStatsViewRange.Month ? DateTime.Today.Day : view == UsageStatsViewRange.Week ? 7 : 182;
                return UsageStatsSelectorOption.Create(
                    ViewId(view),
                    ViewLabel(view),
                    $"{days} 天",
                    ViewGlyph(view),
                    view == selectedView,
                    true,
                    UsageStatsBrushes.Blue,
                    ViewDescription(view));
            });

        ReplaceCollection(ViewOptions, viewOptions);

        var metricOptions = Enum.GetValues<UsageStatsMetric>()
            .Select(metric =>
            {
                var enabled = EffectiveTrack != UsageStatsTrack.NonProxy || metric != UsageStatsMetric.Cost;
                return UsageStatsSelectorOption.Create(
                    MetricId(metric),
                    MetricLabel(metric),
                    metric == UsageStatsMetric.Cost ? "USD" : "令牌",
                    MetricGlyph(metric),
                    metric == EffectiveMetric,
                    enabled,
                    UsageStatsBrushes.Orange,
                    enabled ? MetricDescription(metric) : "非代理轨道没有费用归档，本视图使用令牌口径。");
            });

        ReplaceCollection(MetricOptions, metricOptions);
    }

    private void RebuildKpiCards(IReadOnlyList<UsageStatsRecord> records)
    {
        var inputTokens = records.Sum(record => record.InputTokens);
        var outputTokens = records.Sum(record => record.OutputTokens);
        var cacheReadTokens = records.Sum(record => record.CacheReadTokens);
        var cacheWriteTokens = records.Sum(record => record.CacheWriteTokens);
        var totalTokens = records.Sum(record => record.TotalTokens);
        var cacheEligible = inputTokens + cacheReadTokens + cacheWriteTokens;
        var cacheHitRate = cacheEligible > 0 ? cacheReadTokens * 100.0 / cacheEligible : 0;
        var modelCount = records.Select(record => record.Model).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var cards = new[]
        {
            UsageStatsKpiCard.Create("费用", FormatCurrency(records.Sum(record => record.Cost)), $"{ViewLabel(selectedView)}计价请求", "\uEAFD", UsageStatsBrushes.Orange),
            UsageStatsKpiCard.Create("令牌", FormatCompactNumber(totalTokens), "输入、输出与缓存合计", "\uE945", UsageStatsBrushes.Purple),
            UsageStatsKpiCard.Create("缓存命中率", $"{cacheHitRate:0.0}%", $"缓存读取 {FormatCompactNumber(cacheReadTokens)}", "\uE8F1", UsageStatsBrushes.Teal),
            UsageStatsKpiCard.Create("输入令牌", FormatCompactNumber(inputTokens), "Prompt 与上下文输入", "\uE8E5", UsageStatsBrushes.Blue),
            UsageStatsKpiCard.Create("输出令牌", FormatCompactNumber(outputTokens), "Completion 与工具输出", "\uE8E7", UsageStatsBrushes.Green),
            UsageStatsKpiCard.Create("模型数", modelCount.ToString(CultureInfo.InvariantCulture), $"{records.Count} 条请求记录", "\uE950", UsageStatsBrushes.Pink)
        };

        ReplaceCollection(KpiCards, cards);
    }

    private void RebuildHeatmap(IReadOnlyList<UsageStatsRecord> records)
    {
        var start = RangeStart.Date;
        var end = DateTime.Today.Date;
        var dayCount = (end - start).Days + 1;
        var values = Enumerable.Range(0, dayCount)
            .Select(offset => start.AddDays(offset))
            .ToDictionary(
                day => day,
                day => records
                    .Where(record => record.Date.Date == day)
                    .Sum(record => EffectiveMetric == UsageStatsMetric.Cost ? record.Cost : record.TotalTokens));

        var max = Math.Max(values.Values.DefaultIfEmpty(0).Max(), 1);
        var cells = values
            .OrderBy(pair => pair.Key)
            .Select(pair =>
            {
                var value = pair.Value;
                var intensity = value <= 0 ? 0.16 : 0.28 + Math.Min(value / max, 1) * 0.72;
                var valueText = EffectiveMetric == UsageStatsMetric.Cost ? FormatCurrency(value) : FormatCompactNumber(value);
                return new UsageStatsHeatmapCell(
                    selectedView == UsageStatsViewRange.TwentySixWeeks ? 10 : 18,
                    Math.Round(intensity, 2),
                    BrushForHeatmap(value, max),
                    $"{pair.Key:yyyy/MM/dd} · {valueText}");
            });

        ReplaceCollection(HeatmapCells, cells);
    }

    private void RebuildModelSections(IReadOnlyList<UsageStatsRecord> records)
    {
        var totalForShare = Math.Max(records.Sum(record => EffectiveMetric == UsageStatsMetric.Cost ? record.Cost : record.TotalTokens), 0.0001);
        var grouped = records
            .GroupBy(record => record.Model, StringComparer.OrdinalIgnoreCase)
            .Select(group => UsageStatsModelAggregate.FromRecords(group.Key, group.ToList(), EffectiveMetric, totalForShare, selectedView))
            .OrderByDescending(item => item.SortValue)
            .ThenBy(item => item.Model, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var maxValue = Math.Max(grouped.Select(item => item.SortValue).DefaultIfEmpty(0).Max(), 1);
        var trendItems = grouped
            .Take(8)
            .Select(item => UsageStatsTrendItem.FromAggregate(item, maxValue));
        ReplaceCollection(TrendItems, trendItems);

        var distributionItems = grouped
            .Take(8)
            .Select(item => UsageStatsDistributionItem.FromAggregate(item));
        ReplaceCollection(DistributionItems, distributionItems);

        var detailRows = grouped
            .Select(item => UsageStatsDetailRow.FromAggregate(item));
        ReplaceCollection(DetailRows, detailRows);
    }

    private void RaiseViewProperties()
    {
        OnPropertyChanged(nameof(HeaderSubtitle));
        OnPropertyChanged(nameof(CurrentScopeText));
        OnPropertyChanged(nameof(DataRangeText));
        OnPropertyChanged(nameof(HeatmapTitle));
        OnPropertyChanged(nameof(HeatmapSubtitle));
        OnPropertyChanged(nameof(HeatmapLegendText));
        OnPropertyChanged(nameof(TrendSubtitle));
        OnPropertyChanged(nameof(SortModeText));
        OnPropertyChanged(nameof(DistributionSubtitle));
        OnPropertyChanged(nameof(DistributionTotalText));
        OnPropertyChanged(nameof(DetailSubtitle));
        OnPropertyChanged(nameof(HeaderAccentBrush));
    }

    private static bool TryParseSource(string id, out UsageStatsSourceFamily source)
    {
        source = id switch
        {
            "all" => UsageStatsSourceFamily.All,
            "claude" => UsageStatsSourceFamily.Claude,
            "codex" => UsageStatsSourceFamily.Codex,
            "opencode" => UsageStatsSourceFamily.OpenCode,
            _ => UsageStatsSourceFamily.All
        };

        return id is "all" or "claude" or "codex" or "opencode";
    }

    private static bool TryParseTrack(string id, out UsageStatsTrack track)
    {
        track = id switch
        {
            "proxy" => UsageStatsTrack.Proxy,
            "nonProxy" => UsageStatsTrack.NonProxy,
            _ => UsageStatsTrack.Combined
        };

        return id is "combined" or "proxy" or "nonProxy";
    }

    private static bool TryParseView(string id, out UsageStatsViewRange view)
    {
        view = id switch
        {
            "week" => UsageStatsViewRange.Week,
            "month" => UsageStatsViewRange.Month,
            _ => UsageStatsViewRange.TwentySixWeeks
        };

        return id is "26w" or "week" or "month";
    }

    private static bool TryParseMetric(string id, out UsageStatsMetric metric)
    {
        metric = id == "tokens" ? UsageStatsMetric.Tokens : UsageStatsMetric.Cost;
        return id is "cost" or "tokens";
    }

    private static string SourceId(UsageStatsSourceFamily source) => source switch
    {
        UsageStatsSourceFamily.Claude => "claude",
        UsageStatsSourceFamily.Codex => "codex",
        UsageStatsSourceFamily.OpenCode => "opencode",
        _ => "all"
    };

    private static string SourceLabel(UsageStatsSourceFamily source) => source switch
    {
        UsageStatsSourceFamily.Claude => "Claude",
        UsageStatsSourceFamily.Codex => "Codex",
        UsageStatsSourceFamily.OpenCode => "OpenCode",
        _ => "综合"
    };

    private static string SourceGlyph(UsageStatsSourceFamily source) => source switch
    {
        UsageStatsSourceFamily.Claude => "\uE753",
        UsageStatsSourceFamily.Codex => "\uE943",
        UsageStatsSourceFamily.OpenCode => "\uE950",
        _ => "\uE8A5"
    };

    private static string SourceDescription(UsageStatsSourceFamily source) => source switch
    {
        UsageStatsSourceFamily.Claude => "只查看 Claude Gateway 本地账本口径。",
        UsageStatsSourceFamily.Codex => "查看 Codex，并可拆分代理与非代理轨道。",
        UsageStatsSourceFamily.OpenCode => "只查看 OpenCode 本地用量。",
        _ => "汇总 Claude、Codex、OpenCode 三类来源。"
    };

    private static string TrackId(UsageStatsTrack track) => track switch
    {
        UsageStatsTrack.Proxy => "proxy",
        UsageStatsTrack.NonProxy => "nonProxy",
        _ => "combined"
    };

    private static string TrackLabel(UsageStatsTrack track) => track switch
    {
        UsageStatsTrack.Proxy => "代理",
        UsageStatsTrack.NonProxy => "非代理",
        _ => "合计"
    };

    private static string TrackGlyph(UsageStatsTrack track) => track switch
    {
        UsageStatsTrack.Proxy => "\uE8D7",
        UsageStatsTrack.NonProxy => "\uE8EC",
        _ => "\uE8A5"
    };

    private static string TrackDescription(UsageStatsTrack track) => track switch
    {
        UsageStatsTrack.Proxy => "Codex 代理归档记录，包含费用和令牌。",
        UsageStatsTrack.NonProxy => "Codex 非代理本地日志，按令牌展示。",
        _ => "Codex 代理与非代理合并。"
    };

    private static string ViewId(UsageStatsViewRange view) => view switch
    {
        UsageStatsViewRange.Week => "week",
        UsageStatsViewRange.Month => "month",
        _ => "26w"
    };

    private static string ViewLabel(UsageStatsViewRange view) => view switch
    {
        UsageStatsViewRange.Week => "本周",
        UsageStatsViewRange.Month => "本月",
        _ => "26 周"
    };

    private static string ViewGlyph(UsageStatsViewRange view) => view switch
    {
        UsageStatsViewRange.Week => "\uE787",
        UsageStatsViewRange.Month => "\uE8BF",
        _ => "\uE9D2"
    };

    private static string ViewDescription(UsageStatsViewRange view) => view switch
    {
        UsageStatsViewRange.Week => "最近 7 天视图，适合观察短期变化。",
        UsageStatsViewRange.Month => "本月视图，适合看当月预算与模型分布。",
        _ => "近 26 周视图，对齐原版长期热力图。"
    };

    private static string MetricId(UsageStatsMetric metric) => metric == UsageStatsMetric.Tokens ? "tokens" : "cost";

    private static string MetricLabel(UsageStatsMetric metric) => metric == UsageStatsMetric.Tokens ? "令牌" : "费用";

    private static string MetricGlyph(UsageStatsMetric metric) => metric == UsageStatsMetric.Tokens ? "\uE945" : "\uEAFD";

    private static string MetricDescription(UsageStatsMetric metric) => metric == UsageStatsMetric.Tokens
        ? "用令牌总量排序、着色和计算占比。"
        : "用费用排序、着色和计算占比。";

    private static SolidColorBrush AccentForSource(UsageStatsSourceFamily source) => source switch
    {
        UsageStatsSourceFamily.Claude => UsageStatsBrushes.Orange,
        UsageStatsSourceFamily.Codex => UsageStatsBrushes.Indigo,
        UsageStatsSourceFamily.OpenCode => UsageStatsBrushes.Teal,
        _ => UsageStatsBrushes.Blue
    };

    private static SolidColorBrush BrushForHeatmap(double value, double max)
    {
        if (value <= 0)
        {
            return UsageStatsBrushes.WithOpacity(UsageStatsBrushes.Gray, 0.18);
        }

        var ratio = Math.Clamp(value / max, 0, 1);
        return UsageStatsBrushes.Create(
            (byte)(45 - ratio * 12),
            (byte)(184 - ratio * 42),
            (byte)(128 - ratio * 38),
            0.45 + ratio * 0.55);
    }

    private static string FormatCurrency(double value) => value <= 0 ? "$0.00" : $"${value:0.00}";

    private static string FormatCompactNumber(double value)
    {
        return value switch
        {
            >= 1_000_000 => $"{value / 1_000_000:0.##}M",
            >= 1_000 => $"{value / 1_000:0.#}K",
            _ => value.ToString("0", CultureInfo.InvariantCulture)
        };
    }

    private static string FormatSignedPercent(double value)
    {
        if (Math.Abs(value) < 0.05)
        {
            return "持平";
        }

        return value > 0 ? $"+{value:0.0}%" : $"{value:0.0}%";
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

    public enum UsageStatsSourceFamily
    {
        All,
        Claude,
        Codex,
        OpenCode
    }

    public enum UsageStatsTrack
    {
        Combined,
        Proxy,
        NonProxy
    }

    public enum UsageStatsViewRange
    {
        TwentySixWeeks,
        Week,
        Month
    }

    public enum UsageStatsMetric
    {
        Cost,
        Tokens
    }

    public sealed class UsageStatsRecord
    {
        public UsageStatsRecord(
            UsageStatsSourceFamily source,
            UsageStatsTrack track,
            string model,
            DateTime date,
            double cost,
            int inputTokens,
            int outputTokens,
            int cacheReadTokens,
            int cacheWriteTokens)
        {
            Source = source;
            Track = track;
            Model = model;
            Date = date.Date;
            Cost = cost;
            InputTokens = inputTokens;
            OutputTokens = outputTokens;
            CacheReadTokens = cacheReadTokens;
            CacheWriteTokens = cacheWriteTokens;
        }

        public UsageStatsSourceFamily Source { get; }
        public UsageStatsTrack Track { get; }
        public string Model { get; }
        public DateTime Date { get; }
        public double Cost { get; }
        public int InputTokens { get; }
        public int OutputTokens { get; }
        public int CacheReadTokens { get; }
        public int CacheWriteTokens { get; }
        public int TotalTokens => InputTokens + OutputTokens + CacheReadTokens + CacheWriteTokens;
    }

    public sealed class UsageStatsModelAggregate
    {
        private UsageStatsModelAggregate(
            string model,
            IReadOnlyList<UsageStatsRecord> records,
            UsageStatsMetric metric,
            double totalForShare,
            UsageStatsViewRange viewRange)
        {
            Model = model;
            Records = records;
            Cost = records.Sum(record => record.Cost);
            InputTokens = records.Sum(record => record.InputTokens);
            OutputTokens = records.Sum(record => record.OutputTokens);
            CacheReadTokens = records.Sum(record => record.CacheReadTokens);
            CacheWriteTokens = records.Sum(record => record.CacheWriteTokens);
            Tokens = records.Sum(record => record.TotalTokens);
            SortValue = metric == UsageStatsMetric.Cost ? Cost : Tokens;
            Share = SortValue / totalForShare * 100;
            AccentBrush = UsageStatsBrushes.Palette[Math.Abs(Model.GetHashCode()) % UsageStatsBrushes.Palette.Count];
            SourceText = string.Join("、", records.Select(record => SourceLabel(record.Source)).Distinct());
            TrackText = BuildTrackText(records);
            SparklineBars = BuildSparklineBars(records, metric, viewRange, AccentBrush);
            PreviousDelta = CalculatePreviousDelta(records, metric, viewRange, SortValue);
        }

        public string Model { get; }
        public IReadOnlyList<UsageStatsRecord> Records { get; }
        public double Cost { get; }
        public int InputTokens { get; }
        public int OutputTokens { get; }
        public int CacheReadTokens { get; }
        public int CacheWriteTokens { get; }
        public int Tokens { get; }
        public double SortValue { get; }
        public double Share { get; }
        public double PreviousDelta { get; }
        public string SourceText { get; }
        public string TrackText { get; }
        public SolidColorBrush AccentBrush { get; }
        public IReadOnlyList<UsageStatsSparkBar> SparklineBars { get; }
        public string ValueText => Cost > 0 ? FormatCurrency(Cost) : FormatCompactNumber(Tokens);

        public static UsageStatsModelAggregate FromRecords(
            string model,
            IReadOnlyList<UsageStatsRecord> records,
            UsageStatsMetric metric,
            double totalForShare,
            UsageStatsViewRange viewRange)
        {
            return new UsageStatsModelAggregate(model, records, metric, totalForShare, viewRange);
        }

        private static string BuildTrackText(IReadOnlyCollection<UsageStatsRecord> records)
        {
            var tracks = records
                .Where(record => record.Source == UsageStatsSourceFamily.Codex)
                .Select(record => TrackLabel(record.Track))
                .Distinct()
                .ToList();

            if (tracks.Count == 0)
            {
                return "合计";
            }

            return tracks.Count == 1 ? tracks[0] : "混合";
        }

        private static IReadOnlyList<UsageStatsSparkBar> BuildSparklineBars(
            IReadOnlyList<UsageStatsRecord> records,
            UsageStatsMetric metric,
            UsageStatsViewRange viewRange,
            SolidColorBrush accentBrush)
        {
            var bucketCount = viewRange == UsageStatsViewRange.TwentySixWeeks ? 12 : 10;
            var start = DateTime.Today.AddDays(viewRange switch
            {
                UsageStatsViewRange.Week => -6,
                UsageStatsViewRange.Month => -Math.Max(DateTime.Today.Day - 1, 0),
                _ => -181
            });

            var days = Math.Max((DateTime.Today.Date - start.Date).Days + 1, 1);
            var bucketSize = Math.Max((int)Math.Ceiling(days / (double)bucketCount), 1);
            var values = new double[bucketCount];

            foreach (var record in records)
            {
                var index = Math.Clamp((record.Date.Date - start.Date).Days / bucketSize, 0, bucketCount - 1);
                values[index] += metric == UsageStatsMetric.Cost ? record.Cost : record.TotalTokens;
            }

            var max = Math.Max(values.DefaultIfEmpty(0).Max(), 1);
            return values.Select(value =>
            {
                var height = value <= 0 ? 5 : 6 + value / max * 22;
                return new UsageStatsSparkBar(Math.Round(height, 1), UsageStatsBrushes.WithOpacity(accentBrush, value <= 0 ? 0.22 : 0.76));
            }).ToList();
        }

        private static double CalculatePreviousDelta(
            IReadOnlyList<UsageStatsRecord> records,
            UsageStatsMetric metric,
            UsageStatsViewRange viewRange,
            double currentValue)
        {
            var currentDays = viewRange switch
            {
                UsageStatsViewRange.Week => 7,
                UsageStatsViewRange.Month => Math.Max(DateTime.Today.Day, 1),
                _ => 182
            };

            var previousEnd = DateTime.Today.AddDays(-currentDays);
            var previousStart = previousEnd.AddDays(-currentDays + 1);
            var previous = records
                .Where(record => record.Date.Date >= previousStart.Date && record.Date.Date <= previousEnd.Date)
                .Sum(record => metric == UsageStatsMetric.Cost ? record.Cost : record.TotalTokens);

            if (previous <= 0)
            {
                return currentValue > 0 ? 100 : 0;
            }

            return (currentValue - previous) / previous * 100;
        }
    }

    public sealed class UsageStatsSelectorOption
    {
        public static UsageStatsSelectorOption Create(
            string id,
            string label,
            string countText,
            string glyph,
            bool isSelected,
            bool isEnabled,
            SolidColorBrush accentBrush,
            string description)
        {
            return new UsageStatsSelectorOption
            {
                Id = id,
                Label = label,
                CountText = countText,
                Glyph = glyph,
                IsEnabled = isEnabled,
                Description = description,
                BackgroundBrush = isSelected ? UsageStatsBrushes.WithOpacity(accentBrush, 0.18) : UsageStatsBrushes.NeutralBackground,
                BorderBrush = isSelected ? UsageStatsBrushes.WithOpacity(accentBrush, 0.42) : UsageStatsBrushes.NeutralBorder,
                ForegroundBrush = isSelected ? accentBrush : UsageStatsBrushes.PrimaryText
            };
        }

        public string Id { get; private init; } = string.Empty;
        public string Label { get; private init; } = string.Empty;
        public string CountText { get; private init; } = string.Empty;
        public string Glyph { get; private init; } = string.Empty;
        public bool IsEnabled { get; private init; }
        public string Description { get; private init; } = string.Empty;
        public SolidColorBrush BackgroundBrush { get; private init; } = UsageStatsBrushes.NeutralBackground;
        public SolidColorBrush BorderBrush { get; private init; } = UsageStatsBrushes.NeutralBorder;
        public SolidColorBrush ForegroundBrush { get; private init; } = UsageStatsBrushes.PrimaryText;
    }

    public sealed class UsageStatsKpiCard
    {
        public static UsageStatsKpiCard Create(string title, string value, string detail, string glyph, SolidColorBrush accentBrush)
        {
            return new UsageStatsKpiCard
            {
                Title = title,
                Value = value,
                Detail = detail,
                Glyph = glyph,
                AccentBrush = accentBrush,
                IconBackgroundBrush = UsageStatsBrushes.WithOpacity(accentBrush, 0.13),
                BackgroundBrush = UsageStatsBrushes.WithOpacity(accentBrush, 0.055),
                BorderBrush = UsageStatsBrushes.WithOpacity(accentBrush, 0.18)
            };
        }

        public string Title { get; private init; } = string.Empty;
        public string Value { get; private init; } = string.Empty;
        public string Detail { get; private init; } = string.Empty;
        public string Glyph { get; private init; } = string.Empty;
        public SolidColorBrush AccentBrush { get; private init; } = UsageStatsBrushes.Blue;
        public SolidColorBrush IconBackgroundBrush { get; private init; } = UsageStatsBrushes.NeutralBackground;
        public SolidColorBrush BackgroundBrush { get; private init; } = UsageStatsBrushes.NeutralBackground;
        public SolidColorBrush BorderBrush { get; private init; } = UsageStatsBrushes.NeutralBorder;
    }

    public sealed class UsageStatsHeatmapCell
    {
        public UsageStatsHeatmapCell(double cellSize, double opacity, SolidColorBrush fillBrush, string tooltip)
        {
            CellSize = cellSize;
            Opacity = opacity;
            FillBrush = fillBrush;
            Tooltip = tooltip;
        }

        public double CellSize { get; }
        public double Opacity { get; }
        public SolidColorBrush FillBrush { get; }
        public string Tooltip { get; }
    }

    public sealed class UsageStatsTrendItem
    {
        public static UsageStatsTrendItem FromAggregate(UsageStatsModelAggregate aggregate, double maxValue)
        {
            var valueText = aggregate.SortValue == aggregate.Cost
                ? FormatCurrency(aggregate.SortValue)
                : FormatCompactNumber(aggregate.SortValue);

            return new UsageStatsTrendItem
            {
                Model = aggregate.Model,
                SourceText = aggregate.SourceText,
                Percent = Math.Round(aggregate.SortValue / maxValue * 100, 1),
                ValueText = valueText,
                ChangeText = FormatSignedPercent(aggregate.PreviousDelta),
                DetailText = $"{FormatCompactNumber(aggregate.Tokens)} Tokens · 缓存 {FormatCompactNumber(aggregate.CacheReadTokens)}",
                AccentBrush = aggregate.AccentBrush,
                ChangeBrush = aggregate.PreviousDelta >= 0 ? UsageStatsBrushes.Green : UsageStatsBrushes.Red
            };
        }

        public string Model { get; private init; } = string.Empty;
        public string SourceText { get; private init; } = string.Empty;
        public double Percent { get; private init; }
        public string ValueText { get; private init; } = string.Empty;
        public string ChangeText { get; private init; } = string.Empty;
        public string DetailText { get; private init; } = string.Empty;
        public SolidColorBrush AccentBrush { get; private init; } = UsageStatsBrushes.Blue;
        public SolidColorBrush ChangeBrush { get; private init; } = UsageStatsBrushes.Green;
    }

    public sealed class UsageStatsDistributionItem
    {
        public static UsageStatsDistributionItem FromAggregate(UsageStatsModelAggregate aggregate)
        {
            return new UsageStatsDistributionItem
            {
                Model = aggregate.Model,
                Share = Math.Round(aggregate.Share, 1),
                ShareText = $"{aggregate.Share:0.0}%",
                ValueText = aggregate.ValueText,
                AccentBrush = aggregate.AccentBrush
            };
        }

        public string Model { get; private init; } = string.Empty;
        public double Share { get; private init; }
        public string ShareText { get; private init; } = string.Empty;
        public string ValueText { get; private init; } = string.Empty;
        public SolidColorBrush AccentBrush { get; private init; } = UsageStatsBrushes.Blue;
    }

    public sealed class UsageStatsDetailRow
    {
        public static UsageStatsDetailRow FromAggregate(UsageStatsModelAggregate aggregate)
        {
            var cacheEligible = aggregate.InputTokens + aggregate.CacheReadTokens + aggregate.CacheWriteTokens;
            var cacheHit = cacheEligible > 0 ? aggregate.CacheReadTokens * 100.0 / cacheEligible : 0;

            return new UsageStatsDetailRow
            {
                Model = aggregate.Model,
                SourceText = aggregate.SourceText,
                TrackText = aggregate.TrackText,
                CostText = aggregate.Cost <= 0 && aggregate.TrackText == "非代理" ? "—" : FormatCurrency(aggregate.Cost),
                TokensText = FormatCompactNumber(aggregate.Tokens),
                ShareText = $"{aggregate.Share:0.0}%",
                TokenBreakdownText = $"输入 {FormatCompactNumber(aggregate.InputTokens)} · 输出 {FormatCompactNumber(aggregate.OutputTokens)} · 命中 {cacheHit:0.0}%",
                AccentBrush = aggregate.AccentBrush,
                SparklineBars = aggregate.SparklineBars
            };
        }

        public string Model { get; private init; } = string.Empty;
        public string SourceText { get; private init; } = string.Empty;
        public string TrackText { get; private init; } = string.Empty;
        public string CostText { get; private init; } = string.Empty;
        public string TokensText { get; private init; } = string.Empty;
        public string ShareText { get; private init; } = string.Empty;
        public string TokenBreakdownText { get; private init; } = string.Empty;
        public SolidColorBrush AccentBrush { get; private init; } = UsageStatsBrushes.Blue;
        public IReadOnlyList<UsageStatsSparkBar> SparklineBars { get; private init; } = [];
    }

    public sealed class UsageStatsSparkBar
    {
        public UsageStatsSparkBar(double height, SolidColorBrush fillBrush)
        {
            Height = height;
            FillBrush = fillBrush;
        }

        public double Height { get; }
        public SolidColorBrush FillBrush { get; }
    }

    private static class UsageStatsLocalRecordLoader
    {
        private static readonly string[] CandidateExtensions = [".json", ".jsonl", ".log", ".txt", ".csv"];

        public static List<UsageStatsRecord> Load(WindowsAppPaths paths, WindowsFeatureStatus status)
        {
            if (!status.PathChecks.Any(check => check.Exists))
            {
                return [];
            }

            var records = new List<UsageStatsRecord>();
            foreach (var file in EnumerateCandidateFiles(paths.UsageArchiveDirectory, paths.LogsDirectory))
            {
                records.AddRange(ReadFileRecords(file));
            }

            return records
                .Where(record => record.TotalTokens > 0 || record.Cost > 0)
                .OrderByDescending(record => record.Date)
                .ThenBy(record => record.Model, StringComparer.OrdinalIgnoreCase)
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

        private static IEnumerable<UsageStatsRecord> ReadFileRecords(FileInfo file)
        {
            if (!file.Exists || file.Length > 2_000_000)
            {
                yield break;
            }

            var extension = file.Extension.ToLowerInvariant();
            if (extension is ".json")
            {
                foreach (var record in ReadJsonFileRecords(file))
                {
                    yield return record;
                }

                yield break;
            }

            if (extension is ".jsonl")
            {
                foreach (var record in ReadJsonLineRecords(file))
                {
                    yield return record;
                }

                yield break;
            }

            foreach (var record in ReadTextRecords(file))
            {
                yield return record;
            }
        }

        private static IEnumerable<UsageStatsRecord> ReadJsonFileRecords(FileInfo file)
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
                foreach (var record in ReadJsonRecords(document.RootElement, file))
                {
                    yield return record;
                }
            }
        }

        private static IEnumerable<UsageStatsRecord> ReadJsonLineRecords(FileInfo file)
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
                    foreach (var record in ReadJsonRecords(document.RootElement, file))
                    {
                        yield return record;
                    }
                }
            }
        }

        private static IEnumerable<UsageStatsRecord> ReadJsonRecords(JsonElement element, FileInfo file)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var record in ReadJsonRecords(item, file))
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

            if (TryBuildJsonRecord(element, file, out var current))
            {
                yield return current;
            }

            foreach (var property in element.EnumerateObject())
            {
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    foreach (var nested in ReadJsonRecords(property.Value, file))
                    {
                        yield return nested;
                    }
                }
            }
        }

        private static bool TryBuildJsonRecord(JsonElement element, FileInfo file, out UsageStatsRecord record)
        {
            var inputTokens = FindInt(element, "inputTokens", "input_tokens", "prompt_tokens", "promptTokens");
            var outputTokens = FindInt(element, "outputTokens", "output_tokens", "completion_tokens", "completionTokens");
            var cacheReadTokens = FindInt(element, "cacheReadTokens", "cache_read_tokens", "cached_input_tokens");
            var cacheWriteTokens = FindInt(element, "cacheWriteTokens", "cache_write_tokens");
            var totalTokens = FindInt(element, "totalTokens", "total_tokens", "tokens");
            var cost = FindDouble(element, "cost", "costUsd", "cost_usd", "amountUsd", "amount_usd");

            if (inputTokens + outputTokens + cacheReadTokens + cacheWriteTokens == 0 && totalTokens > 0)
            {
                inputTokens = totalTokens;
            }

            if (inputTokens + outputTokens + cacheReadTokens + cacheWriteTokens == 0 && cost <= 0)
            {
                record = default!;
                return false;
            }

            var model = FirstNonEmpty(FindString(element, "model", "modelName", "model_name", "deployment", "engine"), Path.GetFileNameWithoutExtension(file.Name));
            var sourceHint = FirstNonEmpty(FindString(element, "source", "sourceId", "provider", "providerId", "app"), file.FullName);
            var trackHint = FirstNonEmpty(FindString(element, "track", "ledger", "mode"), file.FullName);
            var date = FindDate(element) ?? file.LastWriteTime;

            record = new UsageStatsRecord(
                GuessSource(sourceHint),
                GuessTrack(trackHint, file.FullName),
                model,
                date,
                Math.Round(cost, 4),
                inputTokens,
                outputTokens,
                cacheReadTokens,
                cacheWriteTokens);
            return true;
        }

        private static IEnumerable<UsageStatsRecord> ReadTextRecords(FileInfo file)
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
                var totalTokens = MatchInt(line, @"(?i)\b(?:totalTokens|total_tokens|tokens)\b\D{0,12}([0-9][0-9,]*)");
                var inputTokens = MatchInt(line, @"(?i)\b(?:inputTokens|input_tokens|prompt_tokens)\b\D{0,12}([0-9][0-9,]*)");
                var outputTokens = MatchInt(line, @"(?i)\b(?:outputTokens|output_tokens|completion_tokens)\b\D{0,12}([0-9][0-9,]*)");
                var cost = MatchDouble(line, @"(?i)\b(?:cost|costUsd|amountUsd)\b\D{0,12}([0-9]+(?:\.[0-9]+)?)");

                if (inputTokens + outputTokens == 0 && totalTokens > 0)
                {
                    inputTokens = totalTokens;
                }

                if (inputTokens + outputTokens == 0 && cost <= 0)
                {
                    continue;
                }

                var model = MatchText(line, @"(?i)\bmodel\b\D{0,8}([A-Za-z0-9._:/+-]+)") ?? Path.GetFileNameWithoutExtension(file.Name);
                var date = MatchDate(line) ?? file.LastWriteTime;
                yield return new UsageStatsRecord(
                    GuessSource(file.FullName),
                    GuessTrack(line, file.FullName),
                    model,
                    date,
                    Math.Round(cost, 4),
                    inputTokens,
                    outputTokens,
                    0,
                    0);
            }
        }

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
                    int.TryParse(property.Value.GetString(), NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value))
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

        private static DateTime? FindDate(JsonElement element)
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

        private static UsageStatsSourceFamily GuessSource(string hint)
        {
            if (hint.Contains("claude", StringComparison.OrdinalIgnoreCase))
            {
                return UsageStatsSourceFamily.Claude;
            }

            if (hint.Contains("opencode", StringComparison.OrdinalIgnoreCase))
            {
                return UsageStatsSourceFamily.OpenCode;
            }

            return UsageStatsSourceFamily.Codex;
        }

        private static UsageStatsTrack GuessTrack(string hint, string fallback)
        {
            var text = $"{hint} {fallback}";
            if (text.Contains("nonproxy", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("non-proxy", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("非代理", StringComparison.OrdinalIgnoreCase))
            {
                return UsageStatsTrack.NonProxy;
            }

            return text.Contains("codex", StringComparison.OrdinalIgnoreCase)
                ? UsageStatsTrack.Proxy
                : UsageStatsTrack.Combined;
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

        private static string FirstNonEmpty(params string?[] values) =>
            values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "本机记录";
    }

    public static class UsageStatsBrushes
    {
        public static SolidColorBrush Indigo { get; } = Create(94, 92, 230);
        public static SolidColorBrush Purple { get; } = Create(146, 87, 214);
        public static SolidColorBrush Blue { get; } = Create(42, 120, 246);
        public static SolidColorBrush Teal { get; } = Create(18, 156, 142);
        public static SolidColorBrush Green { get; } = Create(31, 155, 89);
        public static SolidColorBrush Orange { get; } = Create(218, 126, 36);
        public static SolidColorBrush Pink { get; } = Create(210, 85, 132);
        public static SolidColorBrush Red { get; } = Create(210, 62, 72);
        public static SolidColorBrush Gray { get; } = Create(116, 122, 132);
        public static SolidColorBrush PrimaryText { get; } = Create(235, 239, 245);
        public static SolidColorBrush NeutralBackground { get; } = Create(31, 35, 35, 0.92);
        public static SolidColorBrush NeutralBorder { get; } = Create(73, 82, 82, 0.88);

        public static IReadOnlyList<SolidColorBrush> Palette { get; } =
        [
            Blue,
            Orange,
            Green,
            Purple,
            Pink,
            Teal,
            Indigo,
            Red
        ];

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
}
