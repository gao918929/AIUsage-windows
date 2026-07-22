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

public sealed partial class InboxPage : Page, INotifyPropertyChanged
{
    private const string AllFilterId = "all";
    private readonly DispatcherTimer countdownTimer = new();
    private readonly WindowsAppPaths appPaths;
    private readonly List<InboxAlertMessage> allAlerts;
    private readonly List<InboxResetAccount> allResetAccounts;
    private string selectedFilter = AllFilterId;
    private string searchText = string.Empty;
    private string statusMessage = string.Empty;
    private DateTimeOffset lastCountdownRefresh = DateTimeOffset.Now;
    private int visibleAlertCount;
    private int visibleResetCount;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<InboxProviderAlertGroup> VisibleAlertGroups { get; } = new();
    public ObservableCollection<InboxProviderResetGroup> VisibleResetGroups { get; } = new();
    public ObservableCollection<InboxFilterChip> FilterChips { get; } = new();
    public ObservableCollection<InboxSummaryChip> SummaryChips { get; } = new();

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public string LastUpdatedText => $"本地消息快照 · 重置倒计时更新于 {lastCountdownRefresh.ToLocalTime():HH:mm:ss}";
    public string VisibleSummaryText => $"当前 {visibleAlertCount + visibleResetCount} 条";
    public string AlertSectionCountText => $"{visibleAlertCount} 条";
    public string ResetSectionCountText => $"{visibleResetCount} 个账号";
    public Visibility AlertsSectionVisibility => visibleAlertCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ResettingSoonSectionVisibility => visibleResetCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyStateVisibility => visibleAlertCount == 0 && visibleResetCount == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MarkAllReadButtonVisibility => allAlerts.Any(alert => !alert.IsHidden && !alert.IsRead) ? Visibility.Visible : Visibility.Collapsed;
    public SolidColorBrush AlertHeaderBrush => InboxBrushFactory.Orange;
    public SolidColorBrush AlertHeaderBackgroundBrush => InboxBrushFactory.WithOpacity(InboxBrushFactory.Orange, 0.12);
    public SolidColorBrush ResetHeaderBrush => InboxBrushFactory.Teal;
    public SolidColorBrush ResetHeaderBackgroundBrush => InboxBrushFactory.WithOpacity(InboxBrushFactory.Teal, 0.12);

    public InboxPage()
    {
        InitializeComponent();
        DataContext = this;

        appPaths = WindowsAppPaths.Create();
        var scanner = new WindowsFeatureScanner(appPaths);
        var inboxStatus = scanner.Scan(AppSectionId.Inbox);
        allAlerts = LoadLocalAlerts(appPaths, inboxStatus, DateTimeOffset.Now);
        allResetAccounts = LoadLocalResetAccounts(appPaths, inboxStatus, DateTimeOffset.Now);
        RefreshCountdowns();
        ApplyFilters(allAlerts.Count == 0 && allResetAccounts.Count == 0
            ? $"本机未发现数据；扫描日志目录 {appPaths.LogsDirectory} 和账号资料目录 {appPaths.ProfilesDirectory} 后等待导入。"
            : $"已从本机设置、账号资料和日志目录载入 {allAlerts.Count} 条提醒、{allResetAccounts.Count} 个重置窗口。");

        countdownTimer.Interval = TimeSpan.FromSeconds(30);
        countdownTimer.Tick += CountdownTimer_Tick;
        Loaded += InboxPage_Loaded;
        Unloaded += InboxPage_Unloaded;
    }

    private void InboxPage_Loaded(object sender, RoutedEventArgs e)
    {
        countdownTimer.Start();
    }

    private void InboxPage_Unloaded(object sender, RoutedEventArgs e)
    {
        countdownTimer.Stop();
    }

    private void CountdownTimer_Tick(object? sender, object e)
    {
        RefreshCountdowns();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        searchText = SearchBox.Text.Trim();
        ApplyFilters();
    }

    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            selectedFilter = id;
            ApplyFilters();
        }
    }

    private void MarkAllAlertsReadButton_Click(object sender, RoutedEventArgs e)
    {
        var candidates = GetFilteredAlerts(includeHiddenForHiddenFilter: false)
            .Where(alert => !alert.IsRead)
            .ToList();

        foreach (var alert in candidates)
        {
            alert.IsRead = true;
        }

        ApplyFilters(candidates.Count == 0
            ? "当前没有未读告警。"
            : $"已将 {candidates.Count} 条告警标记为已读。");
    }

    private void RefreshCountdownButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshCountdowns("已刷新所有账号的重置倒计时。");
    }

    private void AlertActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InboxAlertMessage alert, Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "read":
                alert.IsRead = true;
                ApplyFilters($"已读：{alert.Title}");
                break;
            case "hide":
                alert.IsHidden = !alert.IsHidden;
                ApplyFilters(alert.IsHidden
                    ? $"已隐藏 {alert.ProviderName} 的告警：{alert.Title}"
                    : $"已恢复 {alert.ProviderName} 的告警：{alert.Title}");
                break;
            case "open":
                StatusMessage = $"已打开账号：{alert.ProviderName} · {alert.AccountLabel}";
                break;
        }
    }

    private void ResetActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InboxResetAccount account, Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "hide":
                account.IsHidden = !account.IsHidden;
                ApplyFilters(account.IsHidden
                    ? $"已隐藏 {account.ProviderName} 的重置提醒：{account.AccountName}"
                    : $"已恢复 {account.ProviderName} 的重置提醒：{account.AccountName}");
                break;
            case "open":
                StatusMessage = $"已打开账号：{account.ProviderName} · {account.AccountLabel}";
                break;
        }
    }

    private void RefreshCountdowns(string? message = null)
    {
        lastCountdownRefresh = DateTimeOffset.Now;
        foreach (var account in allResetAccounts)
        {
            account.UpdateCountdown(lastCountdownRefresh);
        }

        OnPropertyChanged(nameof(LastUpdatedText));

        if (message is not null)
        {
            StatusMessage = message;
        }
    }

    private void ApplyFilters(string? message = null)
    {
        var alerts = GetFilteredAlerts(includeHiddenForHiddenFilter: true).ToList();
        var resets = GetFilteredResetAccounts().ToList();

        visibleAlertCount = alerts.Count;
        visibleResetCount = resets.Count;

        ReplaceCollection(VisibleAlertGroups, BuildAlertGroups(alerts));
        ReplaceCollection(VisibleResetGroups, BuildResetGroups(resets));
        RebuildFilterChips();
        RebuildSummaryChips();
        NotifyPageCountsChanged();

        StatusMessage = message ?? CreateFilterStatusMessage();
    }

    private IEnumerable<InboxAlertMessage> GetFilteredAlerts(bool includeHiddenForHiddenFilter)
    {
        return allAlerts
            .Where(alert => MatchesFilter(alert, includeHiddenForHiddenFilter))
            .Where(MatchesSearch)
            .OrderByDescending(alert => alert.SortScore)
            .ThenBy(alert => alert.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(alert => alert.ReceivedAt);
    }

    private IEnumerable<InboxResetAccount> GetFilteredResetAccounts()
    {
        return allResetAccounts
            .Where(MatchesFilter)
            .Where(MatchesSearch)
            .OrderBy(account => account.ResetAt)
            .ThenBy(account => account.ProviderName, StringComparer.OrdinalIgnoreCase);
    }

    private bool MatchesFilter(InboxAlertMessage alert, bool includeHiddenForHiddenFilter)
    {
        return selectedFilter switch
        {
            "unread" => !alert.IsHidden && !alert.IsRead,
            "critical" => !alert.IsHidden && alert.Tone == InboxAlertTone.Critical,
            "watch" => !alert.IsHidden && alert.Tone == InboxAlertTone.Watch,
            "info" => !alert.IsHidden && alert.Tone == InboxAlertTone.Info,
            "reset" => false,
            "hidden" => includeHiddenForHiddenFilter && alert.IsHidden,
            _ => !alert.IsHidden
        };
    }

    private bool MatchesFilter(InboxResetAccount account)
    {
        return selectedFilter switch
        {
            "critical" => !account.IsHidden && account.IsExpired,
            "reset" => !account.IsHidden,
            "hidden" => account.IsHidden,
            "unread" or "watch" or "info" => false,
            _ => !account.IsHidden
        };
    }

    private bool MatchesSearch(InboxAlertMessage alert)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return alert.ProviderName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || alert.AccountLabel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || alert.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || alert.Body.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || alert.ToneText.Contains(searchText, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesSearch(InboxResetAccount account)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return account.ProviderName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.AccountName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.AccountLabel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.ResetWindowText.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.StatusText.Contains(searchText, StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<InboxProviderAlertGroup> BuildAlertGroups(IEnumerable<InboxAlertMessage> alerts)
    {
        return alerts
            .GroupBy(alert => alert.ProviderId)
            .Select(group =>
            {
                var first = group.First();
                return new InboxProviderAlertGroup(
                    first.ProviderId,
                    first.ProviderName,
                    first.ProviderInitials,
                    first.AccentBrush,
                    group.ToList());
            })
            .OrderBy(group => group.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private IReadOnlyList<InboxProviderResetGroup> BuildResetGroups(IEnumerable<InboxResetAccount> accounts)
    {
        return accounts
            .GroupBy(account => account.ProviderId)
            .Select(group =>
            {
                var first = group.First();
                return new InboxProviderResetGroup(
                    first.ProviderId,
                    first.ProviderName,
                    first.ProviderInitials,
                    first.AccentBrush,
                    group.ToList());
            })
            .OrderBy(group => group.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void RebuildFilterChips()
    {
        var activeAlerts = allAlerts.Where(alert => !alert.IsHidden).ToList();
        var activeResets = allResetAccounts.Where(account => !account.IsHidden).ToList();
        var hiddenCount = allAlerts.Count(alert => alert.IsHidden) + allResetAccounts.Count(account => account.IsHidden);
        var criticalCount = activeAlerts.Count(alert => alert.Tone == InboxAlertTone.Critical)
            + activeResets.Count(account => account.IsExpired);

        var chips = new[]
        {
            InboxFilterChip.Create(AllFilterId, "全部", activeAlerts.Count + activeResets.Count, "\uE715", selectedFilter == AllFilterId, InboxBrushFactory.Indigo),
            InboxFilterChip.Create("unread", "未读", activeAlerts.Count(alert => !alert.IsRead), "\uE7F4", selectedFilter == "unread", InboxBrushFactory.Blue),
            InboxFilterChip.Create("critical", "告急", criticalCount, "\uE7BA", selectedFilter == "critical", InboxBrushFactory.Red),
            InboxFilterChip.Create("watch", "偏低", activeAlerts.Count(alert => alert.Tone == InboxAlertTone.Watch), "\uE783", selectedFilter == "watch", InboxBrushFactory.Orange),
            InboxFilterChip.Create("info", "信息", activeAlerts.Count(alert => alert.Tone == InboxAlertTone.Info), "\uE946", selectedFilter == "info", InboxBrushFactory.Teal),
            InboxFilterChip.Create("reset", "重置", activeResets.Count, "\uE823", selectedFilter == "reset", InboxBrushFactory.Green),
            InboxFilterChip.Create("hidden", "已隐藏", hiddenCount, "\uED1A", selectedFilter == "hidden", InboxBrushFactory.Gray)
        };

        ReplaceCollection(FilterChips, chips);
    }

    private void RebuildSummaryChips()
    {
        var activeAlerts = allAlerts.Where(alert => !alert.IsHidden).ToList();
        var activeResets = allResetAccounts.Where(account => !account.IsHidden).ToList();
        var quotaAlertCount = activeAlerts.Count(alert => alert.HasQuota);
        var expiredCount = activeResets.Count(account => account.IsExpired);
        var hiddenCount = allAlerts.Count(alert => alert.IsHidden) + allResetAccounts.Count(account => account.IsHidden);

        var chips = new[]
        {
            InboxSummaryChip.Create((activeAlerts.Count + activeResets.Count).ToString(), "当前消息", "\uE715", InboxBrushFactory.Indigo),
            InboxSummaryChip.Create(activeAlerts.Count(alert => !alert.IsRead).ToString(), "未读告警", "\uE7F4", InboxBrushFactory.Blue),
            InboxSummaryChip.Create(quotaAlertCount.ToString(), "配额告警", "\uE7BA", InboxBrushFactory.Orange),
            InboxSummaryChip.Create(activeResets.Count.ToString(), "重置账号", "\uE823", InboxBrushFactory.Teal),
            InboxSummaryChip.Create(expiredCount.ToString(), "已过期", "\uE783", InboxBrushFactory.Red),
            InboxSummaryChip.Create(hiddenCount.ToString(), "已隐藏", "\uED1A", InboxBrushFactory.Gray)
        };

        ReplaceCollection(SummaryChips, chips);
    }

    private string CreateFilterStatusMessage()
    {
        if (visibleAlertCount == 0 && visibleResetCount == 0)
        {
            if (allAlerts.Count == 0 && allResetAccounts.Count == 0)
            {
                return $"本机未发现数据；扫描日志目录 {appPaths.LogsDirectory} 后等待导入。";
            }

            return selectedFilter == "hidden"
                ? "没有隐藏消息；当前可见消息保持在主列表中。"
                : "当前筛选下没有消息；调整搜索词或筛选即可继续查看。";
        }

        return $"当前显示 {visibleAlertCount} 条告警、{visibleResetCount} 个重置账号。";
    }

    private void NotifyPageCountsChanged()
    {
        OnPropertyChanged(nameof(VisibleSummaryText));
        OnPropertyChanged(nameof(AlertSectionCountText));
        OnPropertyChanged(nameof(ResetSectionCountText));
        OnPropertyChanged(nameof(AlertsSectionVisibility));
        OnPropertyChanged(nameof(ResettingSoonSectionVisibility));
        OnPropertyChanged(nameof(EmptyStateVisibility));
        OnPropertyChanged(nameof(MarkAllReadButtonVisibility));
    }

    private static List<InboxAlertMessage> LoadLocalAlerts(
        WindowsAppPaths paths,
        WindowsFeatureStatus status,
        DateTimeOffset now)
    {
        if (!status.PathChecks.Any(check => check.Exists))
        {
            return [];
        }

        var alerts = new List<InboxAlertMessage>();
        foreach (var check in status.PathChecks.Where(check => check.Exists))
        {
            var provider = ProviderFor(check.Path);
            alerts.Add(new InboxAlertMessage(
                $"path-{Slug(check.Label)}",
                provider.Id,
                provider.Name,
                provider.Initials,
                "本机路径",
                check.Path,
                $"{check.Label}已检测",
                $"本机扫描已找到：{check.Path}",
                InboxAlertTone.Info,
                now,
                provider.Brush,
                true,
                []));
        }

        foreach (var file in EnumerateCandidateFiles(paths.LogsDirectory, paths.ProfilesDirectory, paths.SettingsDirectory).Take(160))
        {
            alerts.AddRange(ReadAlertFile(file, now));
        }

        return alerts
            .GroupBy(alert => alert.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(alert => alert.ReceivedAt).First())
            .OrderByDescending(alert => alert.SortScore)
            .ThenByDescending(alert => alert.ReceivedAt)
            .Take(80)
            .ToList();
    }

    private static List<InboxResetAccount> LoadLocalResetAccounts(
        WindowsAppPaths paths,
        WindowsFeatureStatus status,
        DateTimeOffset now)
    {
        if (!status.PathChecks.Any(check => check.Exists))
        {
            return [];
        }

        var accounts = new List<InboxResetAccount>();
        foreach (var file in EnumerateCandidateFiles(paths.ProfilesDirectory, paths.LogsDirectory, paths.SettingsDirectory).Take(160))
        {
            accounts.AddRange(ReadResetFile(file, now));
        }

        return accounts
            .GroupBy(account => account.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(account => account.ResetAt).First())
            .OrderBy(account => account.ResetAt)
            .Take(80)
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
                    .Take(300)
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

    private static IEnumerable<InboxAlertMessage> ReadAlertFile(FileInfo file, DateTimeOffset now)
    {
        if (!file.Exists || file.Length > 2_000_000)
        {
            yield break;
        }

        if (file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var alert in ReadJsonAlertFile(file, now))
            {
                yield return alert;
            }

            yield break;
        }

        if (file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var alert in ReadJsonLineAlerts(file, now))
            {
                yield return alert;
            }

            yield break;
        }

        foreach (var alert in ReadTextAlerts(file, now))
        {
            yield return alert;
        }
    }

    private static IEnumerable<InboxResetAccount> ReadResetFile(FileInfo file, DateTimeOffset now)
    {
        if (!file.Exists || file.Length > 2_000_000)
        {
            yield break;
        }

        if (file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var account in ReadJsonResetFile(file, now))
            {
                yield return account;
            }

            yield break;
        }

        if (file.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var account in ReadJsonLineResets(file, now))
            {
                yield return account;
            }

            yield break;
        }

        foreach (var account in ReadTextResets(file, now))
        {
            yield return account;
        }
    }

    private static IEnumerable<InboxAlertMessage> ReadJsonAlertFile(FileInfo file, DateTimeOffset now)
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
            foreach (var alert in ReadJsonAlerts(document.RootElement, file, now))
            {
                yield return alert;
            }
        }
    }

    private static IEnumerable<InboxResetAccount> ReadJsonResetFile(FileInfo file, DateTimeOffset now)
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
            foreach (var account in ReadJsonResets(document.RootElement, file, now))
            {
                yield return account;
            }
        }
    }

    private static IEnumerable<InboxAlertMessage> ReadJsonLineAlerts(FileInfo file, DateTimeOffset now)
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
                foreach (var alert in ReadJsonAlerts(document.RootElement, file, now))
                {
                    yield return alert;
                }
            }
        }
    }

    private static IEnumerable<InboxResetAccount> ReadJsonLineResets(FileInfo file, DateTimeOffset now)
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
                foreach (var account in ReadJsonResets(document.RootElement, file, now))
                {
                    yield return account;
                }
            }
        }
    }

    private static IEnumerable<InboxAlertMessage> ReadJsonAlerts(JsonElement element, FileInfo file, DateTimeOffset now)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var alert in ReadJsonAlerts(item, file, now))
                {
                    yield return alert;
                }
            }

            yield break;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (TryBuildJsonAlert(element, file, now, out var current))
        {
            yield return current;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                foreach (var alert in ReadJsonAlerts(property.Value, file, now))
                {
                    yield return alert;
                }
            }
        }
    }

    private static IEnumerable<InboxResetAccount> ReadJsonResets(JsonElement element, FileInfo file, DateTimeOffset now)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var account in ReadJsonResets(item, file, now))
                {
                    yield return account;
                }
            }

            yield break;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (TryBuildJsonReset(element, file, now, out var current))
        {
            yield return current;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                foreach (var account in ReadJsonResets(property.Value, file, now))
                {
                    yield return account;
                }
            }
        }
    }

    private static bool TryBuildJsonAlert(JsonElement element, FileInfo file, DateTimeOffset now, out InboxAlertMessage alert)
    {
        var title = FirstNonEmpty(FindString(element, "title", "name", "event"), "本机状态记录");
        var body = FirstNonEmpty(FindString(element, "message", "body", "detail", "description", "error"), file.FullName);
        var severity = FirstNonEmpty(FindString(element, "severity", "level", "tone", "status"), body, title);
        var quotas = BuildQuotaWindows(element);

        if (quotas.Count == 0 && !ContainsAlertSignal($"{severity} {body} {title}"))
        {
            alert = default!;
            return false;
        }

        var provider = ProviderFor(FirstNonEmpty(FindString(element, "provider", "providerId", "source", "app"), file.FullName));
        var accountName = SanitizeLabel(FirstNonEmpty(FindString(element, "account", "accountName", "profile", "workspace", "user"), AccountNameFor(file)));
        var receivedAt = FindDate(element, "receivedAt", "createdAt", "created_at", "timestamp", "date", "time") ?? SafeLastWriteTime(file, now);
        var tone = GuessTone(severity, quotas);

        alert = new InboxAlertMessage(
            $"alert-{Slug(provider.Id)}-{Slug(accountName)}-{Slug(title)}-{receivedAt.ToUnixTimeSeconds()}",
            provider.Id,
            provider.Name,
            provider.Initials,
            accountName,
            file.FullName,
            Shorten(title, 48),
            Shorten(body, 160),
            tone,
            receivedAt,
            provider.Brush,
            false,
            quotas);
        return true;
    }

    private static bool TryBuildJsonReset(JsonElement element, FileInfo file, DateTimeOffset now, out InboxResetAccount account)
    {
        var resetAt = FindDate(element, "resetAt", "resetsAt", "windowResetAt", "window_reset_at", "quotaResetAt", "quota_reset_at", "nextResetAt", "next_reset_at");
        if (resetAt is null)
        {
            account = default!;
            return false;
        }

        var provider = ProviderFor(FirstNonEmpty(FindString(element, "provider", "providerId", "source", "app"), file.FullName));
        var accountName = SanitizeLabel(FirstNonEmpty(FindString(element, "account", "accountName", "profile", "workspace", "user"), AccountNameFor(file)));
        var resetWindow = Shorten(FirstNonEmpty(FindString(element, "window", "resetWindow", "quotaWindow", "period"), "本机重置窗口"), 32);

        account = new InboxResetAccount(
            $"reset-{Slug(provider.Id)}-{Slug(accountName)}-{resetAt.Value.ToUnixTimeSeconds()}",
            provider.Id,
            provider.Name,
            provider.Initials,
            accountName,
            file.FullName,
            resetWindow,
            resetAt.Value,
            provider.Brush,
            BuildQuotaWindows(element));
        account.UpdateCountdown(now);
        return true;
    }

    private static IEnumerable<InboxAlertMessage> ReadTextAlerts(FileInfo file, DateTimeOffset now)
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
            if (!ContainsAlertSignal(line))
            {
                continue;
            }

            var provider = ProviderFor($"{file.FullName} {line}");
            var quotas = BuildQuotaWindows(line);
            var tone = GuessTone(line, quotas);
            var receivedAt = MatchDate(line) ?? SafeLastWriteTime(file, now);
            var title = tone switch
            {
                InboxAlertTone.Critical => "本机日志告急",
                InboxAlertTone.Watch => "本机日志提醒",
                _ => "本机日志记录"
            };
            var accountName = AccountNameFor(file);

            yield return new InboxAlertMessage(
                $"alert-{Slug(provider.Id)}-{Slug(file.Name)}-{receivedAt.ToUnixTimeSeconds()}-{Math.Abs(line.GetHashCode())}",
                provider.Id,
                provider.Name,
                provider.Initials,
                accountName,
                file.FullName,
                title,
                Shorten(line.Trim(), 160),
                tone,
                receivedAt,
                provider.Brush,
                false,
                quotas);
        }
    }

    private static IEnumerable<InboxResetAccount> ReadTextResets(FileInfo file, DateTimeOffset now)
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
            if (!line.Contains("reset", StringComparison.OrdinalIgnoreCase) && !line.Contains("重置", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var resetAt = MatchDate(line);
            if (resetAt is null)
            {
                continue;
            }

            var provider = ProviderFor($"{file.FullName} {line}");
            var accountName = AccountNameFor(file);
            var account = new InboxResetAccount(
                $"reset-{Slug(provider.Id)}-{Slug(file.Name)}-{resetAt.Value.ToUnixTimeSeconds()}",
                provider.Id,
                provider.Name,
                provider.Initials,
                accountName,
                file.FullName,
                "本机重置窗口",
                resetAt.Value,
                provider.Brush,
                BuildQuotaWindows(line));
            account.UpdateCountdown(now);
            yield return account;
        }
    }

    private static bool ContainsAlertSignal(string text) =>
        Regex.IsMatch(text, @"(?i)\b(error|fail|failed|warn|warning|quota|limit|rate|throttle|reset|credential|auth|import)\b")
        || text.Contains("告警", StringComparison.OrdinalIgnoreCase)
        || text.Contains("失败", StringComparison.OrdinalIgnoreCase)
        || text.Contains("配额", StringComparison.OrdinalIgnoreCase)
        || text.Contains("重置", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<InboxQuotaWindow> BuildQuotaWindows(JsonElement element)
    {
        var windows = new List<InboxQuotaWindow>();
        AddQuota(windows, "剩余额度", FindDouble(element, "remainingPercent", "remaining_percent", "quotaRemainingPercent", "quota_remaining_percent", "remaining"));
        AddQuota(windows, "已用额度", 100 - FindDouble(element, "availablePercent", "available_percent"));
        AddQuota(windows, "限制窗口", FindDouble(element, "percent", "percentage", "usagePercent", "usage_percent"));
        return windows.Take(3).ToList();
    }

    private static IReadOnlyList<InboxQuotaWindow> BuildQuotaWindows(string text)
    {
        var windows = new List<InboxQuotaWindow>();
        var match = Regex.Match(text, @"(?i)(?:remaining|quota|limit|available|剩余|配额|额度)\D{0,16}([0-9]{1,3}(?:\.[0-9]+)?)\s*%");
        if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent))
        {
            AddQuota(windows, "本机剩余", percent);
        }

        return windows;
    }

    private static void AddQuota(List<InboxQuotaWindow> windows, string label, double percent)
    {
        if (percent < 0 || percent > 100)
        {
            return;
        }

        if (percent == 0 && windows.Any(window => window.Label == label))
        {
            return;
        }

        windows.Add(new InboxQuotaWindow(label, percent, BrushForPercent(percent)));
    }

    private static InboxAlertTone GuessTone(string text, IReadOnlyList<InboxQuotaWindow> quotas)
    {
        if (text.Contains("critical", StringComparison.OrdinalIgnoreCase)
            || text.Contains("error", StringComparison.OrdinalIgnoreCase)
            || text.Contains("fail", StringComparison.OrdinalIgnoreCase)
            || text.Contains("告急", StringComparison.OrdinalIgnoreCase)
            || text.Contains("失败", StringComparison.OrdinalIgnoreCase)
            || quotas.Any(quota => quota.Percent <= 10))
        {
            return InboxAlertTone.Critical;
        }

        if (text.Contains("warn", StringComparison.OrdinalIgnoreCase)
            || text.Contains("quota", StringComparison.OrdinalIgnoreCase)
            || text.Contains("limit", StringComparison.OrdinalIgnoreCase)
            || text.Contains("rate", StringComparison.OrdinalIgnoreCase)
            || text.Contains("偏低", StringComparison.OrdinalIgnoreCase)
            || text.Contains("配额", StringComparison.OrdinalIgnoreCase)
            || quotas.Any(quota => quota.Percent <= 30))
        {
            return InboxAlertTone.Watch;
        }

        return InboxAlertTone.Info;
    }

    private static SolidColorBrush BrushForPercent(double percent) =>
        percent <= 10 ? InboxBrushFactory.Red : percent <= 35 ? InboxBrushFactory.Orange : InboxBrushFactory.Green;

    private static (string Id, string Name, string Initials, SolidColorBrush Brush) ProviderFor(string hint)
    {
        if (hint.Contains("claude", StringComparison.OrdinalIgnoreCase))
        {
            return ("claude", "Claude", "CL", InboxBrushFactory.Purple);
        }

        if (hint.Contains("opencode", StringComparison.OrdinalIgnoreCase))
        {
            return ("opencode", "OpenCode", "OC", InboxBrushFactory.Teal);
        }

        if (hint.Contains("copilot", StringComparison.OrdinalIgnoreCase) || hint.Contains("github", StringComparison.OrdinalIgnoreCase))
        {
            return ("copilot", "GitHub Copilot", "GH", InboxBrushFactory.Blue);
        }

        return ("codex", "Codex", "CX", InboxBrushFactory.Indigo);
    }

    private static string AccountNameFor(FileInfo file) =>
        SanitizeLabel(FirstNonEmpty(file.Directory?.Name, Path.GetFileNameWithoutExtension(file.Name), "本机记录"));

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
                return value;
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                double.TryParse(property.Value.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
        }

        return -1;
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

    private static DateTimeOffset? FindDate(JsonElement element, params string[] names)
    {
        var text = FindString(element, names);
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

    private static DateTimeOffset? MatchDate(string text)
    {
        var match = Regex.Match(text, @"\b\d{4}-\d{2}-\d{2}(?:[T ][0-9:.+-Z]+)?\b");
        return match.Success ? ParseDate(match.Value) : null;
    }

    private static DateTimeOffset? ParseDate(string text)
    {
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value)
            ? value
            : null;
    }

    private static DateTimeOffset SafeLastWriteTime(FileInfo file, DateTimeOffset fallback)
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

    private static string SanitizeLabel(string value)
    {
        var text = value.Trim().Trim('"', '\'', ',', ';');
        return string.IsNullOrWhiteSpace(text) ? "本机记录" : text;
    }

    private static string Shorten(string text, int maxLength)
    {
        var normalized = Regex.Replace(text.Trim(), @"\s+", " ");
        return normalized.Length <= maxLength ? normalized : $"{normalized[..Math.Max(0, maxLength - 1)]}…";
    }

    private static string Slug(string value)
    {
        var slug = Regex.Replace(value.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "local" : slug;
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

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
}

public enum InboxAlertTone
{
    Critical,
    Watch,
    Info
}

public sealed class InboxProviderAlertGroup
{
    public InboxProviderAlertGroup(
        string providerId,
        string providerName,
        string providerInitials,
        SolidColorBrush accentBrush,
        IReadOnlyList<InboxAlertMessage> messages)
    {
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        AccentBrush = accentBrush;
        AccentSoftBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.14);
        AccentBorderBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.28);
        Messages = messages;
    }

    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public IReadOnlyList<InboxAlertMessage> Messages { get; }
    public string CountText => $"{Messages.Count} 条告警";
}

public sealed class InboxProviderResetGroup
{
    public InboxProviderResetGroup(
        string providerId,
        string providerName,
        string providerInitials,
        SolidColorBrush accentBrush,
        IReadOnlyList<InboxResetAccount> accounts)
    {
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        AccentBrush = accentBrush;
        AccentSoftBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.14);
        AccentBorderBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.28);
        Accounts = accounts;
    }

    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public IReadOnlyList<InboxResetAccount> Accounts { get; }
    public string CountText => $"{Accounts.Count} 个账号";
}

public sealed class InboxAlertMessage : InboxNotifyModel
{
    private bool isRead;
    private bool isHidden;

    public InboxAlertMessage(
        string id,
        string providerId,
        string providerName,
        string providerInitials,
        string accountName,
        string accountLabel,
        string title,
        string body,
        InboxAlertTone tone,
        DateTimeOffset receivedAt,
        SolidColorBrush accentBrush,
        bool isRead,
        IReadOnlyList<InboxQuotaWindow> quotaWindows)
    {
        Id = id;
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        AccountName = accountName;
        AccountLabel = accountLabel;
        Title = title;
        Body = body;
        Tone = tone;
        ReceivedAt = receivedAt;
        AccentBrush = accentBrush;
        AccentSoftBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.14);
        AccentBorderBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.28);
        this.isRead = isRead;
        QuotaWindows = quotaWindows;
    }

    public string Id { get; }
    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public string AccountName { get; }
    public string AccountLabel { get; }
    public string Title { get; }
    public string Body { get; }
    public InboxAlertTone Tone { get; }
    public DateTimeOffset ReceivedAt { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public IReadOnlyList<InboxQuotaWindow> QuotaWindows { get; }
    public bool HasQuota => QuotaWindows.Count > 0;
    public int SortScore => Tone switch
    {
        InboxAlertTone.Critical => 30,
        InboxAlertTone.Watch => 20,
        _ => 10
    };

    public string ToneText => Tone switch
    {
        InboxAlertTone.Critical => "告急",
        InboxAlertTone.Watch => "偏低",
        _ => "信息"
    };

    public string ToneGlyph => Tone switch
    {
        InboxAlertTone.Critical => "\uE7BA",
        InboxAlertTone.Watch => "\uE783",
        _ => "\uE946"
    };

    public SolidColorBrush ToneBrush => Tone switch
    {
        InboxAlertTone.Critical => InboxBrushFactory.Red,
        InboxAlertTone.Watch => InboxBrushFactory.Orange,
        _ => InboxBrushFactory.Blue
    };

    public SolidColorBrush ToneBackgroundBrush => InboxBrushFactory.WithOpacity(ToneBrush, IsRead ? 0.045 : 0.075);
    public SolidColorBrush ToneBorderBrush => InboxBrushFactory.WithOpacity(ToneBrush, IsRead ? 0.14 : 0.24);
    public SolidColorBrush ToneBadgeBackgroundBrush => InboxBrushFactory.WithOpacity(ToneBrush, 0.12);
    public SolidColorBrush ToneBadgeBorderBrush => InboxBrushFactory.WithOpacity(ToneBrush, 0.28);
    public string ReceivedText => $"收到于 {ReceivedAt.ToLocalTime():HH:mm}";
    public Visibility QuotaVisibility => QuotaWindows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility UnreadDotVisibility => !IsRead && !IsHidden ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MarkReadVisibility => !IsRead && !IsHidden ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ReadBadgeVisibility => IsRead ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HiddenBadgeVisibility => IsHidden ? Visibility.Visible : Visibility.Collapsed;
    public double RowOpacity => IsRead ? 0.78 : 1;
    public string HideButtonText => IsHidden ? "恢复" : "隐藏";
    public string HideToolTip => IsHidden ? "恢复这条消息" : "隐藏这条消息";

    public bool IsRead
    {
        get => isRead;
        set
        {
            if (SetProperty(ref isRead, value))
            {
                OnPropertyChanged(nameof(UnreadDotVisibility));
                OnPropertyChanged(nameof(MarkReadVisibility));
                OnPropertyChanged(nameof(ReadBadgeVisibility));
                OnPropertyChanged(nameof(RowOpacity));
                OnPropertyChanged(nameof(ToneBackgroundBrush));
                OnPropertyChanged(nameof(ToneBorderBrush));
            }
        }
    }

    public bool IsHidden
    {
        get => isHidden;
        set
        {
            if (SetProperty(ref isHidden, value))
            {
                OnPropertyChanged(nameof(UnreadDotVisibility));
                OnPropertyChanged(nameof(MarkReadVisibility));
                OnPropertyChanged(nameof(HiddenBadgeVisibility));
                OnPropertyChanged(nameof(HideButtonText));
                OnPropertyChanged(nameof(HideToolTip));
            }
        }
    }
}

public sealed class InboxResetAccount : InboxNotifyModel
{
    private bool isHidden;
    private int totalSeconds;
    private string remainingPrimaryText = string.Empty;
    private string resetAbsoluteText = string.Empty;
    private string statusText = string.Empty;

    public InboxResetAccount(
        string id,
        string providerId,
        string providerName,
        string providerInitials,
        string accountName,
        string accountLabel,
        string resetWindowText,
        DateTimeOffset resetAt,
        SolidColorBrush accentBrush,
        IReadOnlyList<InboxQuotaWindow> quotaWindows)
    {
        Id = id;
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        AccountName = accountName;
        AccountLabel = accountLabel;
        ResetWindowText = resetWindowText;
        ResetAt = resetAt;
        AccentBrush = accentBrush;
        AccentSoftBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.14);
        AccentBorderBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.28);
        CardBorderBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.24);
        QuotaWindows = quotaWindows;
        CountdownUnits.Add(new InboxCountdownUnit("00", "天", false, InboxBrushFactory.Teal));
        CountdownUnits.Add(new InboxCountdownUnit("00", "时", false, InboxBrushFactory.Teal));
        CountdownUnits.Add(new InboxCountdownUnit("00", "分", true, InboxBrushFactory.Teal));
    }

    public string Id { get; }
    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public string AccountName { get; }
    public string AccountLabel { get; }
    public string ResetWindowText { get; }
    public DateTimeOffset ResetAt { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public SolidColorBrush CardBorderBrush { get; }
    public IReadOnlyList<InboxQuotaWindow> QuotaWindows { get; }
    public ObservableCollection<InboxCountdownUnit> CountdownUnits { get; } = new();
    public bool IsExpired => totalSeconds <= 0;
    public SolidColorBrush StatusBrush => IsExpired ? InboxBrushFactory.Red : totalSeconds < 3600 ? InboxBrushFactory.Red : totalSeconds < 21600 ? InboxBrushFactory.Orange : InboxBrushFactory.Teal;
    public SolidColorBrush StatusBackgroundBrush => InboxBrushFactory.WithOpacity(StatusBrush, 0.12);
    public SolidColorBrush StatusBorderBrush => InboxBrushFactory.WithOpacity(StatusBrush, 0.28);
    public SolidColorBrush CardBackgroundBrush => InboxBrushFactory.WithOpacity(StatusBrush, IsExpired ? 0.075 : 0.045);
    public Visibility HiddenBadgeVisibility => IsHidden ? Visibility.Visible : Visibility.Collapsed;
    public string HideButtonText => IsHidden ? "恢复" : "隐藏";
    public string HideToolTip => IsHidden ? "恢复这条重置提醒" : "隐藏这条重置提醒";

    public string RemainingPrimaryText
    {
        get => remainingPrimaryText;
        private set => SetProperty(ref remainingPrimaryText, value);
    }

    public string ResetAbsoluteText
    {
        get => resetAbsoluteText;
        private set => SetProperty(ref resetAbsoluteText, value);
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public bool IsHidden
    {
        get => isHidden;
        set
        {
            if (SetProperty(ref isHidden, value))
            {
                OnPropertyChanged(nameof(HiddenBadgeVisibility));
                OnPropertyChanged(nameof(HideButtonText));
                OnPropertyChanged(nameof(HideToolTip));
            }
        }
    }

    public void UpdateCountdown(DateTimeOffset now)
    {
        totalSeconds = Math.Max(0, (int)Math.Ceiling((ResetAt - now).TotalSeconds));
        var days = totalSeconds / 86400;
        var hours = totalSeconds % 86400 / 3600;
        var minutes = Math.Max(0, totalSeconds % 3600 / 60);
        var highlightBrush = StatusBrush;

        CountdownUnits[0].Update(days.ToString("00"), "天", days > 0, highlightBrush);
        CountdownUnits[1].Update(hours.ToString("00"), "时", days == 0 && hours > 0, highlightBrush);
        CountdownUnits[2].Update(minutes.ToString("00"), "分", days == 0 && hours == 0, highlightBrush);

        StatusText = IsExpired ? "已过期" : totalSeconds < 3600 ? "1 小时内" : "即将重置";
        RemainingPrimaryText = FormatRemaining(days, hours, minutes);
        ResetAbsoluteText = $"重置时间 {ResetAt.ToLocalTime():M月d日 HH:mm}";

        OnPropertyChanged(nameof(IsExpired));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(StatusBackgroundBrush));
        OnPropertyChanged(nameof(StatusBorderBrush));
        OnPropertyChanged(nameof(CardBackgroundBrush));
    }

    private string FormatRemaining(int days, int hours, int minutes)
    {
        if (IsExpired)
        {
            return "等待刷新";
        }

        if (days > 0)
        {
            return $"{days}天 {hours}小时";
        }

        if (hours > 0)
        {
            return $"{hours}小时 {minutes}分钟";
        }

        return $"{Math.Max(1, minutes)}分钟内";
    }
}

public sealed class InboxCountdownUnit : InboxNotifyModel
{
    private string valueText;
    private string unitText;
    private bool isEmphasized;
    private SolidColorBrush accentBrush;

    public InboxCountdownUnit(string valueText, string unitText, bool isEmphasized, SolidColorBrush accentBrush)
    {
        this.valueText = valueText;
        this.unitText = unitText;
        this.isEmphasized = isEmphasized;
        this.accentBrush = accentBrush;
    }

    public string ValueText
    {
        get => valueText;
        private set => SetProperty(ref valueText, value);
    }

    public string UnitText
    {
        get => unitText;
        private set => SetProperty(ref unitText, value);
    }

    public bool IsEmphasized
    {
        get => isEmphasized;
        private set
        {
            if (SetProperty(ref isEmphasized, value))
            {
                OnPropertyChanged(nameof(BackgroundBrush));
                OnPropertyChanged(nameof(BorderBrush));
            }
        }
    }

    public SolidColorBrush AccentBrush
    {
        get => accentBrush;
        private set
        {
            if (SetProperty(ref accentBrush, value))
            {
                OnPropertyChanged(nameof(BackgroundBrush));
                OnPropertyChanged(nameof(BorderBrush));
            }
        }
    }

    public SolidColorBrush BackgroundBrush => IsEmphasized
        ? InboxBrushFactory.WithOpacity(AccentBrush, 0.14)
        : InboxBrushFactory.NeutralBackground;

    public SolidColorBrush BorderBrush => IsEmphasized
        ? InboxBrushFactory.WithOpacity(AccentBrush, 0.30)
        : InboxBrushFactory.NeutralBorder;

    public void Update(string valueText, string unitText, bool isEmphasized, SolidColorBrush accentBrush)
    {
        ValueText = valueText;
        UnitText = unitText;
        IsEmphasized = isEmphasized;
        AccentBrush = accentBrush;
    }
}

public sealed class InboxQuotaWindow
{
    public InboxQuotaWindow(string label, double percent, SolidColorBrush meterBrush)
    {
        Label = label;
        Percent = percent;
        MeterBrush = meterBrush;
        BackgroundBrush = InboxBrushFactory.WithOpacity(meterBrush, 0.10);
        BorderBrush = InboxBrushFactory.WithOpacity(meterBrush, 0.22);
    }

    public string Label { get; }
    public double Percent { get; }
    public string PercentText => $"{Percent:0}%";
    public SolidColorBrush MeterBrush { get; }
    public SolidColorBrush BackgroundBrush { get; }
    public SolidColorBrush BorderBrush { get; }
}

public sealed class InboxFilterChip
{
    public static InboxFilterChip Create(string id, string label, int count, string iconGlyph, bool isSelected, SolidColorBrush accentBrush)
    {
        return new InboxFilterChip
        {
            Id = id,
            Label = label,
            CountText = count.ToString(),
            IconGlyph = iconGlyph,
            ForegroundBrush = isSelected ? accentBrush : InboxBrushFactory.PrimaryText,
            BackgroundBrush = isSelected ? InboxBrushFactory.WithOpacity(accentBrush, 0.18) : InboxBrushFactory.NeutralBackground,
            BorderBrush = isSelected ? InboxBrushFactory.WithOpacity(accentBrush, 0.42) : InboxBrushFactory.NeutralBorder
        };
    }

    public string Id { get; private init; } = string.Empty;
    public string Label { get; private init; } = string.Empty;
    public string CountText { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush ForegroundBrush { get; private init; } = InboxBrushFactory.PrimaryText;
    public SolidColorBrush BackgroundBrush { get; private init; } = InboxBrushFactory.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = InboxBrushFactory.NeutralBorder;
}

public sealed class InboxSummaryChip
{
    public static InboxSummaryChip Create(string value, string label, string iconGlyph, SolidColorBrush accentBrush)
    {
        return new InboxSummaryChip
        {
            Value = value,
            Label = label,
            IconGlyph = iconGlyph,
            AccentBrush = accentBrush,
            IconBackgroundBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.12),
            BackgroundBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.06),
            BorderBrush = InboxBrushFactory.WithOpacity(accentBrush, 0.20)
        };
    }

    public string Value { get; private init; } = string.Empty;
    public string Label { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = InboxBrushFactory.Indigo;
    public SolidColorBrush IconBackgroundBrush { get; private init; } = InboxBrushFactory.NeutralBackground;
    public SolidColorBrush BackgroundBrush { get; private init; } = InboxBrushFactory.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = InboxBrushFactory.NeutralBorder;
}

public abstract class InboxNotifyModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public static class InboxBrushFactory
{
    public static SolidColorBrush Indigo { get; } = Create(94, 92, 230);
    public static SolidColorBrush Purple { get; } = Create(149, 89, 230);
    public static SolidColorBrush Blue { get; } = Create(52, 120, 246);
    public static SolidColorBrush Cyan { get; } = Create(8, 156, 196);
    public static SolidColorBrush Teal { get; } = Create(0, 128, 128);
    public static SolidColorBrush Green { get; } = Create(31, 166, 89);
    public static SolidColorBrush Orange { get; } = Create(221, 132, 34);
    public static SolidColorBrush Red { get; } = Create(216, 64, 72);
    public static SolidColorBrush Gray { get; } = Create(112, 118, 128);
    public static SolidColorBrush PrimaryText { get; } = Create(235, 239, 245);
    public static SolidColorBrush NeutralBackground { get; } = Create(31, 35, 35, 0.92);
    public static SolidColorBrush NeutralBorder { get; } = Create(73, 82, 82, 0.86);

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
