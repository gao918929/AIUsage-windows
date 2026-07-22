using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AIUsage.Windows.Views;

public sealed partial class SubscriptionsPage : Page, INotifyPropertyChanged
{
    private const string AllFilterId = "all";
    private readonly List<SubscriptionProviderGroup> allGroups;
    private string selectedProviderFilter = AllFilterId;
    private string selectedStatusFilter = AllFilterId;
    private string searchText = string.Empty;
    private bool showHiddenAccounts;
    private bool isPageBatchManaging;
    private bool isConnectSourcePickerVisible;
    private string statusMessage = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<SubscriptionProviderGroup> VisibleGroups { get; } = new();
    public ObservableCollection<ProviderFilterChip> SourceFilters { get; } = new();
    public ObservableCollection<ProviderFilterChip> StatusFilters { get; } = new();
    public ObservableCollection<ProviderSummaryChip> SummaryChips { get; } = new();
    public ObservableCollection<ConnectSourceOption> ConnectSourceOptions { get; } = new();

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public string PageBatchButtonText => isPageBatchManaging ? "完成" : "整页批量";

    public string HiddenAccountsButtonText => showHiddenAccounts ? "只看监控" : "已隐藏账号";

    public Visibility PageBatchBarVisibility => isPageBatchManaging ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ConnectSourcePickerVisibility => isConnectSourcePickerVisible ? Visibility.Visible : Visibility.Collapsed;

    public Visibility EmptyStateVisibility => VisibleGroups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility AccountGroupsVisibility => VisibleGroups.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string EmptyStateTitle => AllAccounts().Any()
        ? "没有匹配的账号"
        : "还没有检测到本机订阅账号";

    public string EmptyStateDescription => AllAccounts().Any()
        ? "试试其他来源、状态筛选或搜索关键词。"
        : "连接你正在使用的应用账号，AIUsage 只会在检测到真实本机来源后显示账号卡片。";

    public string SelectedBatchSummaryText
    {
        get
        {
            var visibleCount = VisibleGroups.Sum(group => group.Accounts.Count);
            var selectedCount = AllAccounts().Count(account => account.IsSelected);
            return selectedCount == 0
                ? $"当前筛选 {visibleCount} 个账号，可全选后批量同步、隐藏或恢复。"
                : $"已选择 {selectedCount} 个账号；当前筛选共 {visibleCount} 个账号。";
        }
    }

    public SubscriptionsPage()
    {
        InitializeComponent();
        DataContext = this;

        allGroups = LoadDetectedProviderGroups();
        RefreshConnectSourceOptions();
        var detectedCount = AllAccounts().Count();
        ApplyFilters(detectedCount == 0
            ? "Windows 已检查本机登录位置：还没有检测到本机订阅账号；点击“添加应用”选择连接来源。"
            : $"Windows 已检查本机登录位置：检测到 {detectedCount} 个本机来源。额度窗口等待 Windows 后端刷新。");
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        searchText = SearchBox.Text.Trim();
        ApplyFilters();
    }

    private void SourceFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            selectedProviderFilter = id;
            ApplyFilters();
        }
    }

    private void StatusFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            selectedStatusFilter = id;
            ApplyFilters();
        }
    }

    private void PageBatchButton_Click(object sender, RoutedEventArgs e)
    {
        isPageBatchManaging = !isPageBatchManaging;
        foreach (var account in AllAccounts())
        {
            account.BatchVisibility = isPageBatchManaging ? Visibility.Visible : Visibility.Collapsed;
            if (!isPageBatchManaging)
            {
                account.IsSelected = false;
            }
        }

        OnPropertyChanged(nameof(PageBatchButtonText));
        NotifyBatchStateChanged();
        ApplyFilters(isPageBatchManaging
            ? "整页批量已开启；当前筛选内的账号可加入批量同步、隐藏或恢复。"
            : "整页批量已关闭，账号选择已清空。");
    }

    private void ManageSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        var detected = allGroups
            .Where(group => group.Accounts.Count > 0)
            .Select(group => group.ProviderName)
            .ToList();

        var detectedText = detected.Count == 0 ? "暂无" : string.Join("、", detected);
        StatusMessage = $"已检测来源：{detectedText}。点击“添加应用”可查看可连接来源和登录说明；本页只展示真实检测到的本机账号。";
    }

    private void HiddenAccountsButton_Click(object sender, RoutedEventArgs e)
    {
        showHiddenAccounts = !showHiddenAccounts;
        OnPropertyChanged(nameof(HiddenAccountsButtonText));
        ApplyFilters(showHiddenAccounts
            ? "已显示隐藏账号；可在账号卡片或批量栏中恢复。"
            : "已恢复为监控账号视图。");
    }

    private void AddAppButton_Click(object sender, RoutedEventArgs e)
    {
        isConnectSourcePickerVisible = true;
        OnPropertyChanged(nameof(ConnectSourcePickerVisibility));
        RefreshConnectSourceOptions();
        ApplyFilters("请选择要连接的来源；只有检测到真实本机账号后才会出现在订阅账号列表中。");
    }

    private void CloseConnectSourcePickerButton_Click(object sender, RoutedEventArgs e)
    {
        isConnectSourcePickerVisible = false;
        OnPropertyChanged(nameof(ConnectSourcePickerVisibility));
    }

    private void ConnectSourceOptionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string providerId })
        {
            return;
        }

        var schema = CreateProviderSchemas().FirstOrDefault(item => item.ProviderId == providerId);
        if (schema is null)
        {
            StatusMessage = "此来源暂未登记 Windows 连接路径。";
            return;
        }

        var detectedGroup = CreateDetectedProviderGroup(schema);
        if (detectedGroup is null)
        {
            StatusMessage = $"{schema.ProviderName} 连接说明：{schema.ConnectInstruction}";
            RefreshConnectSourceOptions();
            return;
        }

        AddOrReplaceDetectedProviderGroup(detectedGroup);
        selectedProviderFilter = detectedGroup.ProviderId;
        isConnectSourcePickerVisible = false;
        OnPropertyChanged(nameof(ConnectSourcePickerVisibility));
        ApplyFilters($"已检测到 {detectedGroup.ProviderName} 的 {detectedGroup.Accounts.Count} 个本机来源，已加入订阅账号列表。");
    }

    private void RefreshProviderButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string providerId })
        {
            return;
        }

        var providerName = allGroups.FirstOrDefault(group => group.ProviderId == providerId)?.ProviderName
            ?? CreateProviderSchemas().FirstOrDefault(item => item.ProviderId == providerId)?.ProviderName
            ?? providerId;
        var group = RefreshProviderGroup(providerId);
        if (group is null)
        {
            selectedProviderFilter = AllFilterId;
            ApplyFilters($"已刷新 {providerName}：本机常见位置仍未发现登录凭据。");
            return;
        }

        ApplyFilters($"已刷新 {group.ProviderName}：检测到 {group.Accounts.Count} 个本机来源，额度窗口等待读取。");
    }

    private void AddProviderAccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string providerId })
        {
            return;
        }

        var schema = CreateProviderSchemas().FirstOrDefault(item => item.ProviderId == providerId);
        if (schema is null)
        {
            StatusMessage = "此来源暂未登记 Windows 连接路径。";
            return;
        }

        var group = RefreshProviderGroup(providerId);
        if (group is null)
        {
            ApplyFilters($"{schema.ProviderName} 尚未连接；请完成官方登录或导入到 {schema.PrimarySourceDisplay}。");
            return;
        }

        var connectedAccount = group.Accounts.FirstOrDefault();
        if (connectedAccount is not null)
        {
            connectedAccount.LastRefreshText = "刚刚检查";
            StatusMessage = $"已检查 {group.ProviderName} 导入来源，发现 {connectedAccount.AccountIdentity}；后端接入后会写入 AccountStore。";
            NotifyBatchStateChanged();
            return;
        }

        StatusMessage = $"{group.ProviderName} 尚未连接；请完成官方登录或导入到 {schema.PrimarySourceDisplay}。";
        NotifyBatchStateChanged();
    }

    private void BatchSelectVisibleButton_Click(object sender, RoutedEventArgs e)
    {
        var accounts = VisibleGroups.SelectMany(group => group.Accounts).ToList();
        foreach (var account in accounts)
        {
            account.IsSelected = true;
        }

        NotifyBatchStateChanged();
        StatusMessage = accounts.Count == 0
            ? "当前筛选下没有可选择的账号。"
            : $"已选择当前筛选内的 {accounts.Count} 个账号。";
    }

    private void BatchSyncSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedAccounts = AllAccounts().Where(account => account.IsSelected).ToList();
        if (selectedAccounts.Count == 0)
        {
            StatusMessage = "尚未选择要同步的账号。";
            return;
        }

        foreach (var account in selectedAccounts)
        {
            account.LastRefreshText = "刚刚";
        }

        NotifyBatchStateChanged();
        StatusMessage = $"已为 {selectedAccounts.Count} 个账号标记同步；本机来源已保留，额度读取等待后端接入。";
    }

    private void BatchHideSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedAccounts = AllAccounts().Where(account => account.IsSelected).ToList();
        if (selectedAccounts.Count == 0)
        {
            StatusMessage = "尚未选择要隐藏的账号。";
            return;
        }

        foreach (var account in selectedAccounts)
        {
            account.IsHidden = true;
            account.IsSelected = false;
        }

        ApplyFilters($"已隐藏 {selectedAccounts.Count} 个账号；可通过“已隐藏账号”查看并恢复。");
    }

    private void BatchRestoreSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedAccounts = AllAccounts().Where(account => account.IsSelected).ToList();
        if (selectedAccounts.Count == 0)
        {
            StatusMessage = "尚未选择要恢复的账号。";
            return;
        }

        foreach (var account in selectedAccounts)
        {
            account.IsHidden = false;
            account.IsSelected = false;
        }

        ApplyFilters($"已恢复 {selectedAccounts.Count} 个账号到监控视图。");
    }

    private void AccountSelectionCheckBox_Click(object sender, RoutedEventArgs e)
    {
        var selectedCount = AllAccounts().Count(account => account.IsSelected);
        NotifyBatchStateChanged();
        StatusMessage = selectedCount == 0
            ? "尚未选择账号。"
            : $"已选择 {selectedCount} 个账号，可继续按来源或状态缩小范围。";
    }

    private void AccountActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SubscriptionAccountCard account, Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "activate":
                ActivateAccount(account);
                break;
            case "details":
                account.LastRefreshText = "刚刚查看";
                StatusMessage = BuildDetailsMessage(account);
                break;
            case "sync":
                SyncAccount(account);
                break;
            case "openSource":
                OpenAccountSource(account);
                break;
            case "hide":
                account.IsHidden = !account.IsHidden;
                account.IsSelected = false;
                ApplyFilters(account.IsHidden
                    ? $"已隐藏 {account.AccountName}；可通过“已隐藏账号”查看并恢复。"
                    : $"已恢复 {account.AccountName} 到监控视图。");
                break;
        }
    }

    private void ActivateAccount(SubscriptionAccountCard account)
    {
        account.LastRefreshText = "刚刚查看";
        if (!account.SupportsCliActivation)
        {
            StatusMessage = $"{account.ProviderName} 暂未接入 Windows CLI 账号切换；当前仅展示本机检测状态。";
            return;
        }

        if (account.Status == SubscriptionAccountStatus.NeedsConnection)
        {
            StatusMessage = $"{account.ProviderName} 尚未连接，无法激活；请先导入或完成官方登录。";
            return;
        }

        foreach (var item in AllAccounts().Where(item => item.ProviderId == account.ProviderId))
        {
            item.IsActiveAccount = false;
        }

        account.IsActiveAccount = true;
        StatusMessage = $"已将 {account.AccountName} 标记为当前 CLI 账号；Windows 写回切换等待后端接入。";
    }

    private void SyncAccount(SubscriptionAccountCard account)
    {
        var refreshedGroup = RefreshProviderGroup(account.ProviderId);
        var refreshedAccount = refreshedGroup?.Accounts.FirstOrDefault(item => item.Id == account.Id);
        if (refreshedGroup is null)
        {
            account.LastRefreshText = "刚刚";
            ApplyFilters($"已同步 {account.ProviderName}：未再发现这个本机来源，请重新登录或通过“添加应用”查看连接说明。");
            return;
        }

        if (refreshedAccount is not null)
        {
            refreshedAccount.LastRefreshText = "刚刚";
        }
        else
        {
            account.LastRefreshText = "刚刚";
        }

        ApplyFilters($"已同步 {account.ProviderName} 本机来源；账号检测状态已刷新，额度窗口等待后端读取。");
    }

    private void OpenAccountSource(SubscriptionAccountCard account)
    {
        account.LastRefreshText = "刚刚打开";
        if (TryOpenSourceLocation(account.SourcePath))
        {
            StatusMessage = $"已打开 {account.ProviderName} 的本机来源位置：{DisplayPath(account.SourcePath)}。";
            return;
        }

        StatusMessage = $"{account.ProviderName} 暂无可打开的本机文件；来源提示：{DisplayPath(account.SourcePath)}。";
    }

    private void ApplyFilters(string? message = null)
    {
        var baseAccounts = AllAccounts()
            .Where(account => showHiddenAccounts || !account.IsHidden)
            .ToList();

        var visibleGroups = allGroups
            .Select(group =>
            {
                var accounts = group.Accounts
                    .Where(account => showHiddenAccounts || !account.IsHidden)
                    .Where(account => selectedProviderFilter == AllFilterId || account.ProviderId == selectedProviderFilter)
                    .Where(MatchesStatus)
                    .Where(MatchesSearch)
                    .ToList();

                return group.WithAccounts(accounts);
            })
            .Where(group => group.Accounts.Count > 0)
            .ToList();

        ReplaceCollection(VisibleGroups, visibleGroups);
        RebuildSourceFilters(baseAccounts);
        RebuildStatusFilters(baseAccounts);
        RebuildSummaryChips(baseAccounts);
        RefreshConnectSourceOptions();
        NotifyBatchStateChanged();
        OnPropertyChanged(nameof(EmptyStateVisibility));
        OnPropertyChanged(nameof(AccountGroupsVisibility));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));

        var accountCount = visibleGroups.Sum(group => group.Accounts.Count);
        StatusMessage = message ?? (accountCount == 0
            ? BuildEmptyStatusMessage()
            : $"当前显示 {accountCount} 个账号，来自 {visibleGroups.Count} 个应用来源。");
    }

    private string BuildEmptyStatusMessage()
    {
        return AllAccounts().Any()
            ? "没有匹配的账号；换一个搜索词或筛选条件即可继续查找。"
            : "还没有检测到本机订阅账号；点击“添加应用”选择连接来源。";
    }

    private bool MatchesSearch(SubscriptionAccountCard account)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return account.ProviderName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.AccountName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.AccountIdentity.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.Membership.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.FooterAccountLabel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || account.SourcePath.Contains(searchText, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesStatus(SubscriptionAccountCard account)
    {
        return selectedStatusFilter switch
        {
            "ready" => account.Status == SubscriptionAccountStatus.Ready,
            "attention" => account.Status == SubscriptionAccountStatus.Attention,
            "offline" => account.Status == SubscriptionAccountStatus.Offline,
            "needsConnection" => account.Status == SubscriptionAccountStatus.NeedsConnection,
            _ => true
        };
    }

    private void RebuildSourceFilters(IReadOnlyCollection<SubscriptionAccountCard> baseAccounts)
    {
        var filters = new List<ProviderFilterChip>
        {
            ProviderFilterChip.Create(AllFilterId, "全部来源", baseAccounts.Count, selectedProviderFilter == AllFilterId, BrushFactory.Indigo)
        };

        filters.AddRange(allGroups
            .Select(group => new
            {
                Group = group,
                Count = baseAccounts.Count(account => account.ProviderId == group.ProviderId)
            })
            .Where(item => item.Count > 0)
            .Select(item => ProviderFilterChip.Create(
                item.Group.ProviderId,
                item.Group.ProviderName,
                item.Count,
                selectedProviderFilter == item.Group.ProviderId,
                item.Group.AccentBrush)));

        ReplaceCollection(SourceFilters, filters);
    }

    private void RebuildStatusFilters(IReadOnlyCollection<SubscriptionAccountCard> baseAccounts)
    {
        var filters = new[]
        {
            ProviderFilterChip.Create(AllFilterId, "全部状态", baseAccounts.Count, selectedStatusFilter == AllFilterId, BrushFactory.Indigo),
            ProviderFilterChip.Create("ready", "在线", baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.Ready), selectedStatusFilter == "ready", BrushFactory.Green),
            ProviderFilterChip.Create("attention", "需处理", baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.Attention), selectedStatusFilter == "attention", BrushFactory.Orange),
            ProviderFilterChip.Create("offline", "离线", baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.Offline), selectedStatusFilter == "offline", BrushFactory.Gray),
            ProviderFilterChip.Create("needsConnection", "未连接", baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.NeedsConnection), selectedStatusFilter == "needsConnection", BrushFactory.Blue)
        };

        ReplaceCollection(StatusFilters, filters);
    }

    private void RebuildSummaryChips(IReadOnlyCollection<SubscriptionAccountCard> baseAccounts)
    {
        var chips = new[]
        {
            ProviderSummaryChip.Create(baseAccounts.Count.ToString(), "账号", "\uE716", BrushFactory.Indigo),
            ProviderSummaryChip.Create(baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.Ready).ToString(), "在线", "\uE73E", BrushFactory.Green),
            ProviderSummaryChip.Create(baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.Attention).ToString(), "需处理", "\uE7BA", BrushFactory.Orange),
            ProviderSummaryChip.Create(baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.Offline).ToString(), "离线", "\uE753", BrushFactory.Gray),
            ProviderSummaryChip.Create(baseAccounts.Count(account => account.Status == SubscriptionAccountStatus.NeedsConnection).ToString(), "未连接", "\uE71B", BrushFactory.Blue)
        };

        ReplaceCollection(SummaryChips, chips);
    }

    private SubscriptionProviderGroup? RefreshProviderGroup(string providerId)
    {
        var schema = CreateProviderSchemas().FirstOrDefault(item => item.ProviderId == providerId);
        var index = allGroups.FindIndex(group => group.ProviderId == providerId);
        if (schema is null || index < 0)
        {
            return null;
        }

        var previousStates = allGroups[index].Accounts.ToDictionary(
            account => account.Id,
            account => new AccountInteractionState(account.IsHidden, account.IsSelected, account.IsActiveAccount),
            StringComparer.OrdinalIgnoreCase);

        var refreshedGroup = CreateDetectedProviderGroup(schema);
        if (refreshedGroup is null)
        {
            allGroups.RemoveAt(index);
            return null;
        }

        foreach (var account in refreshedGroup.Accounts)
        {
            if (previousStates.TryGetValue(account.Id, out var state))
            {
                account.IsHidden = state.IsHidden;
                account.IsSelected = state.IsSelected;
                account.IsActiveAccount = state.IsActiveAccount;
            }

            account.BatchVisibility = isPageBatchManaging ? Visibility.Visible : Visibility.Collapsed;
        }

        allGroups[index] = refreshedGroup;
        return refreshedGroup;
    }

    private IEnumerable<SubscriptionAccountCard> AllAccounts()
    {
        return allGroups.SelectMany(group => group.Accounts);
    }

    private void NotifyBatchStateChanged()
    {
        OnPropertyChanged(nameof(PageBatchBarVisibility));
        OnPropertyChanged(nameof(SelectedBatchSummaryText));
    }

    private void AddOrReplaceDetectedProviderGroup(SubscriptionProviderGroup detectedGroup)
    {
        foreach (var account in detectedGroup.Accounts)
        {
            account.BatchVisibility = isPageBatchManaging ? Visibility.Visible : Visibility.Collapsed;
        }

        var index = allGroups.FindIndex(item => item.ProviderId == detectedGroup.ProviderId);
        if (index < 0)
        {
            allGroups.Add(detectedGroup);
            return;
        }

        var previousStates = allGroups[index].Accounts.ToDictionary(
            account => account.Id,
            account => new AccountInteractionState(account.IsHidden, account.IsSelected, account.IsActiveAccount),
            StringComparer.OrdinalIgnoreCase);

        foreach (var account in detectedGroup.Accounts)
        {
            if (previousStates.TryGetValue(account.Id, out var state))
            {
                account.IsHidden = state.IsHidden;
                account.IsSelected = state.IsSelected;
                account.IsActiveAccount = state.IsActiveAccount;
            }
        }

        allGroups[index] = detectedGroup;
    }

    private void RefreshConnectSourceOptions()
    {
        var detectedProviderIds = allGroups
            .Where(group => group.Accounts.Count > 0)
            .Select(group => group.ProviderId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var options = CreateProviderSchemas()
            .Select(schema => new ConnectSourceOption(
                schema.ProviderId,
                schema.ProviderName,
                schema.ProviderInitials,
                schema.PrimarySourceDisplay,
                schema.ConnectInstruction,
                schema.AccentBrush,
                isDetected: detectedProviderIds.Contains(schema.ProviderId)))
            .ToList();

        ReplaceCollection(ConnectSourceOptions, options);
    }

    private static List<SubscriptionProviderGroup> LoadDetectedProviderGroups()
    {
        return CreateProviderSchemas()
            .Where(schema => schema.IsDefault)
            .Select(CreateDetectedProviderGroup)
            .OfType<SubscriptionProviderGroup>()
            .Where(group => group.Accounts.Count > 0)
            .ToList();
    }

    private static SubscriptionProviderGroup? CreateDetectedProviderGroup(ProviderSourceSchema schema)
    {
        var candidates = schema.DiscoverAccounts();
        if (candidates.Count == 0)
        {
            return null;
        }

        var accounts = candidates
            .Select((candidate, index) => CreateDetectedAccount(schema, candidate, index))
            .ToList();

        return new SubscriptionProviderGroup(
            schema.ProviderId,
            schema.ProviderName,
            schema.ProviderInitials,
            schema.AccentBrush,
            accounts);
    }

    private static SubscriptionAccountCard CreateDetectedAccount(ProviderSourceSchema schema, DetectedProviderAccount candidate, int index)
    {
        var headline = candidate.Status == SubscriptionAccountStatus.Attention ? "需刷新" : "待刷新";
        return new SubscriptionAccountCard(
            $"{schema.ProviderId}-{candidate.IdSuffix}",
            schema.ProviderId,
            schema.ProviderName,
            schema.ProviderInitials,
            candidate.AccountName,
            candidate.AccountIdentity,
            candidate.Membership,
            candidate.Status,
            null,
            headline,
            candidate.Subtitle,
            candidate.SourceDisplay,
            FormatLastRefresh(candidate.ModifiedAt),
            schema.AccentBrush,
            supportsCliActivation: schema.SupportsCliActivation,
            sourcePath: candidate.SourcePath,
            isActiveAccount: schema.SupportsCliActivation && index == 0 && candidate.Status != SubscriptionAccountStatus.NeedsConnection,
            windows: CreatePendingQuotaWindows(schema));
    }

    private static IReadOnlyList<QuotaWindowChip> CreatePendingQuotaWindows(ProviderSourceSchema schema)
    {
        return schema.QuotaWindowLabels
            .Select(label => new QuotaWindowChip(label, null, BrushFactory.Gray))
            .ToList();
    }

    private static IReadOnlyList<ProviderSourceSchema> CreateProviderSchemas()
    {
        return
        [
            new ProviderSourceSchema(
                "codex",
                "Codex",
                "CX",
                BrushFactory.Indigo,
                isDefault: true,
                supportsCliActivation: true,
                primarySourcePath: InUserProfile(".codex", "auth.json"),
                connectInstruction: "使用 Codex CLI 或 ChatGPT 登录后，会生成 %USERPROFILE%\\.codex\\auth.json。",
                quotaWindowLabels: ["5小时剩余", "7天剩余"],
                discoverAccounts: DiscoverCodexAccounts),
            new ProviderSourceSchema(
                "gemini",
                "Gemini CLI",
                "GM",
                BrushFactory.Blue,
                isDefault: true,
                supportsCliActivation: true,
                primarySourcePath: InUserProfile(".gemini", "oauth_creds.json"),
                connectInstruction: "完成 Gemini CLI 登录后，会生成 %USERPROFILE%\\.gemini\\oauth_creds.json。",
                quotaWindowLabels: ["5小时剩余", "7天剩余"],
                discoverAccounts: DiscoverGeminiAccounts),
            new ProviderSourceSchema(
                "kimi",
                "Kimi Code",
                "KM",
                BrushFactory.Cyan,
                isDefault: true,
                supportsCliActivation: false,
                primarySourcePath: InUserProfile(".kimi", "config.toml"),
                connectInstruction: "Kimi Code 本机配置通常位于 %USERPROFILE%\\.kimi\\config.toml。",
                quotaWindowLabels: ["5小时剩余", "7天剩余"],
                discoverAccounts: DiscoverKimiAccounts),
            new ProviderSourceSchema(
                "copilot",
                "GitHub Copilot",
                "GH",
                BrushFactory.Green,
                isDefault: true,
                supportsCliActivation: false,
                primarySourcePath: InApplicationData("GitHub CLI", "hosts.yml"),
                connectInstruction: "GitHub CLI 登录后，hosts.yml 可作为 Copilot 账号来源线索。",
                quotaWindowLabels: [],
                discoverAccounts: DiscoverCopilotAccounts),
            new ProviderSourceSchema(
                "droid",
                "Factory Droid",
                "FD",
                BrushFactory.Orange,
                isDefault: true,
                supportsCliActivation: false,
                primarySourcePath: "FACTORY_API_KEY",
                connectInstruction: "设置 FACTORY_API_KEY 环境变量或写入 PowerShell profile 后即可检测。",
                quotaWindowLabels: ["日窗口", "月窗口"],
                discoverAccounts: DiscoverDroidAccounts),
            new ProviderSourceSchema(
                "kiro",
                "Kiro",
                "KR",
                BrushFactory.Purple,
                isDefault: true,
                supportsCliActivation: false,
                primarySourcePath: InUserProfile(".aws", "sso", "cache", "kiro-auth-token.json"),
                connectInstruction: "Kiro IDE 会把 SSO token 写入 %USERPROFILE%\\.aws\\sso\\cache\\kiro-auth-token.json。",
                quotaWindowLabels: [],
                discoverAccounts: DiscoverKiroAccounts),
            new ProviderSourceSchema(
                "claude",
                "Claude Code",
                "CL",
                BrushFactory.Red,
                isDefault: false,
                supportsCliActivation: false,
                primarySourcePath: InUserProfile(".claude.json"),
                connectInstruction: "Claude Code 本机配置可从 %USERPROFILE%\\.claude.json 或 .claude 目录导入。",
                quotaWindowLabels: ["5小时剩余"],
                discoverAccounts: DiscoverClaudeAccounts),
            new ProviderSourceSchema(
                "cursor",
                "Cursor",
                "CU",
                BrushFactory.Gray,
                isDefault: false,
                supportsCliActivation: false,
                primarySourcePath: InApplicationData("Cursor", "User", "globalStorage", "state.vscdb"),
                connectInstruction: "Cursor 账号线索来自 Windows 浏览器会话或 Cursor 全局状态库。",
                quotaWindowLabels: [],
                discoverAccounts: DiscoverCursorAccounts)
        ];
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverCodexAccounts()
    {
        var authPath = InUserProfile(".codex", "auth.json");
        if (!File.Exists(authPath))
        {
            return [];
        }

        var identity = TryReadEmailFromJsonFile(authPath) ?? "当前 ChatGPT 登录";
        return
        [
            CreateFileCandidate(
                authPath,
                accountName: identity,
                accountIdentity: identity,
                membership: "本机文件",
                sourceLabel: "Codex auth.json")
        ];
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverGeminiAccounts()
    {
        var oauthPath = InUserProfile(".gemini", "oauth_creds.json");
        if (!File.Exists(oauthPath))
        {
            return [];
        }

        var identity = TryReadEmailFromJsonFile(oauthPath) ?? "当前 Gemini CLI 登录";
        return
        [
            CreateFileCandidate(
                oauthPath,
                accountName: identity,
                accountIdentity: identity,
                membership: "OAuth",
                sourceLabel: "Gemini oauth_creds.json")
        ];
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverKimiAccounts()
    {
        var configPath = InUserProfile(".kimi", "config.toml");
        if (!File.Exists(configPath))
        {
            return [];
        }

        var apiKey = TryReadKimiApiKey(configPath);
        var identity = apiKey is null ? DisplayPath(configPath) : MaskSecret(apiKey);
        return
        [
            CreateFileCandidate(
                configPath,
                accountName: "Kimi Code 本机配置",
                accountIdentity: identity,
                membership: apiKey is null ? "本机文件" : "API Key",
                sourceLabel: "Kimi config.toml")
        ];
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverCopilotAccounts()
    {
        var paths = ExistingFiles(
            InApplicationData("GitHub CLI", "hosts.yml"),
            InUserProfile(".config", "gh", "hosts.yml"));

        return paths
            .Select(path => CreateFileCandidate(
                path,
                accountName: "GitHub CLI 登录",
                accountIdentity: DisplayPath(path),
                membership: "GitHub CLI",
                sourceLabel: "GitHub CLI hosts.yml"))
            .ToList();
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverDroidAccounts()
    {
        var candidates = new List<DetectedProviderAccount>();
        var envKey = Environment.GetEnvironmentVariable("FACTORY_API_KEY");
        if (!string.IsNullOrWhiteSpace(envKey))
        {
            candidates.Add(new DetectedProviderAccount(
                IdSuffix: $"env-{StableId(envKey)}",
                AccountName: "Factory API Key",
                AccountIdentity: MaskSecret(envKey),
                Membership: "环境变量",
                SourceDisplay: "FACTORY_API_KEY",
                SourcePath: "FACTORY_API_KEY",
                ModifiedAt: null,
                Status: SubscriptionAccountStatus.Ready,
                Subtitle: "已检测到 FACTORY_API_KEY，等待 Windows 后端读取额度窗口"));
        }

        foreach (var profilePath in ExistingFiles(
                     InUserProfile("Documents", "PowerShell", "Microsoft.PowerShell_profile.ps1"),
                     InUserProfile("Documents", "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1"),
                     InUserProfile(".bashrc"),
                     InUserProfile(".zshrc")))
        {
            var apiKey = TryReadFactoryApiKey(profilePath);
            if (apiKey is null)
            {
                continue;
            }

            var id = $"profile-{StableId(profilePath + apiKey)}";
            if (candidates.Any(candidate => candidate.IdSuffix == id))
            {
                continue;
            }

            candidates.Add(CreateFileCandidate(
                profilePath,
                accountName: "Factory API Key",
                accountIdentity: MaskSecret(apiKey),
                membership: "Profile",
                sourceLabel: "FACTORY_API_KEY profile"));
        }

        return candidates;
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverKiroAccounts()
    {
        var tokenPath = InUserProfile(".aws", "sso", "cache", "kiro-auth-token.json");
        if (!File.Exists(tokenPath))
        {
            return [];
        }

        var identity = TryReadFirstJsonString(tokenPath, "email", "accountEmail", "userId", "profile_arn", "profileArn")
            ?? "Kiro IDE session";
        return
        [
            CreateFileCandidate(
                tokenPath,
                accountName: identity,
                accountIdentity: identity,
                membership: "IDE SSO",
                sourceLabel: "Kiro auth token")
        ];
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverClaudeAccounts()
    {
        var paths = ExistingFiles(
            InUserProfile(".claude.json"),
            InUserProfile(".claude", "settings.json"),
            InApplicationData("Claude", "claude_desktop_config.json"));

        return paths
            .Select(path => CreateFileCandidate(
                path,
                accountName: "Claude Code 本机配置",
                accountIdentity: DisplayPath(path),
                membership: "本机文件",
                sourceLabel: "Claude Code config"))
            .ToList();
    }

    private static IReadOnlyList<DetectedProviderAccount> DiscoverCursorAccounts()
    {
        var paths = ExistingFiles(
            InApplicationData("Cursor", "User", "globalStorage", "state.vscdb"),
            InLocalApplicationData("Cursor", "User", "globalStorage", "state.vscdb"));

        return paths
            .Select(path => CreateFileCandidate(
                path,
                accountName: "Cursor 本机状态",
                accountIdentity: DisplayPath(path),
                membership: "本机状态库",
                sourceLabel: "Cursor globalStorage"))
            .ToList();
    }

    private static DetectedProviderAccount CreateFileCandidate(
        string sourcePath,
        string accountName,
        string accountIdentity,
        string membership,
        string sourceLabel)
    {
        var modifiedAt = TryGetModifiedTime(sourcePath);
        var status = IsStale(modifiedAt) ? SubscriptionAccountStatus.Attention : SubscriptionAccountStatus.Ready;
        var subtitle = status == SubscriptionAccountStatus.Attention
            ? "本机凭据较久未更新，建议重新登录后同步额度窗口"
            : "已检测到本机登录来源，等待 Windows 后端读取额度窗口";

        return new DetectedProviderAccount(
            IdSuffix: StableId(sourcePath),
            AccountName: accountName,
            AccountIdentity: accountIdentity,
            Membership: membership,
            SourceDisplay: $"{sourceLabel} · {DisplayPath(sourcePath)}",
            SourcePath: sourcePath,
            ModifiedAt: modifiedAt,
            Status: status,
            Subtitle: subtitle);
    }

    private static string BuildDetailsMessage(SubscriptionAccountCard account)
    {
        var windows = account.Windows.Count == 0
            ? account.RemainingPercentText
            : string.Join("，", account.Windows.Select(window => $"{window.Label} {window.PercentText}"));

        return $"{account.AccountName}：{account.StatusText}；额度窗口 {windows}；来源 {DisplayPath(account.SourcePath)}。";
    }

    private static bool TryOpenSourceLocation(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !LooksLikePath(sourcePath))
        {
            return false;
        }

        try
        {
            if (File.Exists(sourcePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{sourcePath}\"",
                    UseShellExecute = true
                });
                return true;
            }

            if (Directory.Exists(sourcePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = sourcePath,
                    UseShellExecute = true
                });
                return true;
            }

            var directory = Path.GetDirectoryName(sourcePath);
            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = directory,
                    UseShellExecute = true
                });
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static bool LooksLikePath(string value)
    {
        return value.Contains(Path.DirectorySeparatorChar) || value.Contains(Path.AltDirectorySeparatorChar);
    }

    private static IReadOnlyList<string> ExistingFiles(params string[] paths)
    {
        return paths
            .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string InUserProfile(params string[] segments)
    {
        return CombineWithBase(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), segments);
    }

    private static string InApplicationData(params string[] segments)
    {
        return CombineWithBase(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), segments);
    }

    private static string InLocalApplicationData(params string[] segments)
    {
        return CombineWithBase(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), segments);
    }

    private static string CombineWithBase(string basePath, params string[] segments)
    {
        if (string.IsNullOrWhiteSpace(basePath))
        {
            return Path.Combine(segments);
        }

        return Path.Combine(new[] { basePath }.Concat(segments).ToArray());
    }

    private static string DisplayPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !LooksLikePath(path))
        {
            return path;
        }

        return ReplaceKnownRoot(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%")
            ?? ReplaceKnownRoot(path, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%")
            ?? ReplaceKnownRoot(path, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%")
            ?? path;
    }

    private static string? ReplaceKnownRoot(string path, string root, string token)
    {
        if (string.IsNullOrWhiteSpace(root) || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return token + path[root.Length..];
    }

    private static DateTimeOffset? TryGetModifiedTime(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTime(path) : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsStale(DateTimeOffset? modifiedAt)
    {
        return modifiedAt is not null && DateTimeOffset.Now - modifiedAt.Value > TimeSpan.FromDays(45);
    }

    private static string FormatLastRefresh(DateTimeOffset? modifiedAt)
    {
        if (modifiedAt is null)
        {
            return "刚刚检测";
        }

        var local = modifiedAt.Value.LocalDateTime;
        var now = DateTime.Now;
        if (local.Date == now.Date)
        {
            return $"今天 {local:HH:mm}";
        }

        var days = (now.Date - local.Date).Days;
        if (days is > 0 and < 7)
        {
            return $"{days} 天前";
        }

        return local.ToString("yyyy-MM-dd");
    }

    private static string? TryReadEmailFromJsonFile(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            return TryGetJsonString(root, "email")
                ?? TryGetJsonString(root, "accountEmail")
                ?? TryGetNestedJsonString(root, "user", "email")
                ?? TryGetNestedJsonString(root, "tokens", "email")
                ?? TryReadJwtEmail(TryGetJsonString(root, "id_token"))
                ?? TryReadJwtEmail(TryGetNestedJsonString(root, "tokens", "id_token"));
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadFirstJsonString(string path, params string[] propertyNames)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var propertyName in propertyNames)
            {
                var value = TryGetJsonString(document.RootElement, propertyName);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string? TryGetJsonString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(propertyName, out var property) &&
               property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    private static string? TryGetNestedJsonString(JsonElement element, string parentName, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(parentName, out var parent)
            ? TryGetJsonString(parent, propertyName)
            : null;
    }

    private static string? TryReadJwtEmail(string? jwt)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            return null;
        }

        var parts = jwt.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var document = JsonDocument.Parse(json);
            return TryGetJsonString(document.RootElement, "email");
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadKimiApiKey(string configPath)
    {
        try
        {
            var contents = File.ReadAllText(configPath);
            var match = Regex.Match(
                contents,
                @"(?im)^\s*(?:api[_-]?key|kimi_api_key)\s*=\s*[""']?([^""'\s]+)");
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadFactoryApiKey(string profilePath)
    {
        try
        {
            var contents = File.ReadAllText(profilePath);
            var match = Regex.Match(
                contents,
                @"(?im)FACTORY_API_KEY\s*=\s*[""']?(fk-[A-Za-z0-9._-]+)");
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    private static string MaskSecret(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= 10
            ? "****"
            : $"{trimmed[..6]}...{trimmed[^4..]}";
    }

    private static string StableId(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..10].ToLowerInvariant();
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

    private sealed record AccountInteractionState(bool IsHidden, bool IsSelected, bool IsActiveAccount);

    private sealed class ProviderSourceSchema
    {
        public ProviderSourceSchema(
            string providerId,
            string providerName,
            string providerInitials,
            SolidColorBrush accentBrush,
            bool isDefault,
            bool supportsCliActivation,
            string primarySourcePath,
            string connectInstruction,
            IReadOnlyList<string> quotaWindowLabels,
            Func<IReadOnlyList<DetectedProviderAccount>> discoverAccounts)
        {
            ProviderId = providerId;
            ProviderName = providerName;
            ProviderInitials = providerInitials;
            AccentBrush = accentBrush;
            IsDefault = isDefault;
            SupportsCliActivation = supportsCliActivation;
            PrimarySourcePath = primarySourcePath;
            ConnectInstruction = connectInstruction;
            QuotaWindowLabels = quotaWindowLabels;
            DiscoverAccounts = discoverAccounts;
        }

        public string ProviderId { get; }
        public string ProviderName { get; }
        public string ProviderInitials { get; }
        public SolidColorBrush AccentBrush { get; }
        public bool IsDefault { get; }
        public bool SupportsCliActivation { get; }
        public string PrimarySourcePath { get; }
        public string PrimarySourceDisplay => DisplayPath(PrimarySourcePath);
        public string ConnectInstruction { get; }
        public IReadOnlyList<string> QuotaWindowLabels { get; }
        public Func<IReadOnlyList<DetectedProviderAccount>> DiscoverAccounts { get; }
    }

    private sealed record DetectedProviderAccount(
        string IdSuffix,
        string AccountName,
        string AccountIdentity,
        string Membership,
        string SourceDisplay,
        string SourcePath,
        DateTimeOffset? ModifiedAt,
        SubscriptionAccountStatus Status,
        string Subtitle);
}

public enum SubscriptionAccountStatus
{
    Ready,
    Attention,
    Offline,
    NeedsConnection
}

public sealed class SubscriptionProviderGroup
{
    public SubscriptionProviderGroup(
        string providerId,
        string providerName,
        string providerInitials,
        SolidColorBrush accentBrush,
        IReadOnlyList<SubscriptionAccountCard> accounts)
    {
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        AccentBrush = accentBrush;
        AccentSoftBrush = BrushFactory.WithOpacity(accentBrush, 0.14);
        AccentBorderBrush = BrushFactory.WithOpacity(accentBrush, 0.28);
        Accounts = accounts;
    }

    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public IReadOnlyList<SubscriptionAccountCard> Accounts { get; }
    public string AccountCountText => $"{Accounts.Count} 个账号";

    public SubscriptionProviderGroup WithAccounts(IReadOnlyList<SubscriptionAccountCard> accounts)
    {
        return new SubscriptionProviderGroup(ProviderId, ProviderName, ProviderInitials, AccentBrush, accounts);
    }
}

public sealed class SubscriptionAccountCard : NotifyModel
{
    private bool isSelected;
    private bool isActiveAccount;
    private bool isHidden;
    private string lastRefreshText;
    private Visibility batchVisibility = Visibility.Collapsed;

    public SubscriptionAccountCard(
        string id,
        string providerId,
        string providerName,
        string providerInitials,
        string accountName,
        string accountIdentity,
        string membership,
        SubscriptionAccountStatus status,
        double? remainingPercent,
        string remainingHeadline,
        string remainingSubtitle,
        string footerAccountLabel,
        string lastRefreshText,
        SolidColorBrush accentBrush,
        bool supportsCliActivation,
        string sourcePath,
        bool isActiveAccount = false,
        bool isHidden = false,
        IReadOnlyList<QuotaWindowChip>? windows = null)
    {
        Id = id;
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        AccountName = accountName;
        AccountIdentity = accountIdentity;
        Membership = membership;
        Status = status;
        RemainingPercent = remainingPercent;
        RemainingHeadline = remainingHeadline;
        RemainingSubtitle = remainingSubtitle;
        FooterAccountLabel = footerAccountLabel;
        this.lastRefreshText = lastRefreshText;
        AccentBrush = accentBrush;
        AccentSoftBrush = BrushFactory.WithOpacity(accentBrush, 0.14);
        AccentBorderBrush = BrushFactory.WithOpacity(accentBrush, 0.28);
        CardBorderBrush = BrushFactory.WithOpacity(accentBrush, 0.24);
        MeterBrush = remainingPercent.HasValue ? BrushFactory.MeterBrush(remainingPercent.Value) : BrushFactory.Gray;
        SupportsCliActivation = supportsCliActivation;
        SourcePath = sourcePath;
        Windows = windows ?? [];
        this.isActiveAccount = isActiveAccount;
        this.isHidden = isHidden;
    }

    public string Id { get; }
    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public string AccountName { get; }
    public string AccountIdentity { get; }
    public string Membership { get; }
    public SubscriptionAccountStatus Status { get; }
    public double? RemainingPercent { get; }
    public double DisplayRemainingPercent => RemainingPercent ?? 0;
    public string RemainingHeadline { get; }
    public string RemainingSubtitle { get; }
    public string FooterAccountLabel { get; }
    public string SourcePath { get; }
    public bool SupportsCliActivation { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public SolidColorBrush CardBorderBrush { get; }
    public SolidColorBrush MeterBrush { get; }
    public IReadOnlyList<QuotaWindowChip> Windows { get; }
    public string RemainingPercentText => RemainingPercent.HasValue ? $"{RemainingPercent.Value:0}%" : "待刷新";
    public Visibility MultiWindowVisibility => Windows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SingleQuotaVisibility => Windows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility MembershipVisibility => string.IsNullOrWhiteSpace(Membership) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility StatusBadgeVisibility => Status is SubscriptionAccountStatus.Ready ? Visibility.Collapsed : Visibility.Visible;
    public string StatusText => Status switch
    {
        SubscriptionAccountStatus.Attention => "需处理",
        SubscriptionAccountStatus.Offline => "离线",
        SubscriptionAccountStatus.NeedsConnection => "未连接",
        _ => "在线"
    };

    public SolidColorBrush OnlineBrush => Status switch
    {
        SubscriptionAccountStatus.Ready => BrushFactory.Green,
        SubscriptionAccountStatus.Attention => BrushFactory.Orange,
        SubscriptionAccountStatus.Offline => BrushFactory.Gray,
        SubscriptionAccountStatus.NeedsConnection => BrushFactory.Blue,
        _ => BrushFactory.Green
    };

    public SolidColorBrush StatusForegroundBrush => Status switch
    {
        SubscriptionAccountStatus.Attention => BrushFactory.Orange,
        SubscriptionAccountStatus.Offline => BrushFactory.Gray,
        SubscriptionAccountStatus.NeedsConnection => BrushFactory.Blue,
        _ => BrushFactory.Green
    };

    public SolidColorBrush StatusBackgroundBrush => BrushFactory.WithOpacity(StatusForegroundBrush, 0.12);
    public SolidColorBrush StatusBorderBrush => BrushFactory.WithOpacity(StatusForegroundBrush, 0.28);
    public SolidColorBrush MembershipForegroundBrush => AccentBrush;
    public SolidColorBrush MembershipBackgroundBrush => AccentSoftBrush;
    public SolidColorBrush MembershipBorderBrush => AccentBorderBrush;

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    public bool IsActiveAccount
    {
        get => isActiveAccount;
        set
        {
            if (SetProperty(ref isActiveAccount, value))
            {
                OnPropertyChanged(nameof(ActivateButtonText));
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
                OnPropertyChanged(nameof(HideButtonText));
            }
        }
    }

    public string ActivateButtonText => IsActiveAccount ? "当前" : SupportsCliActivation ? "激活" : "说明";

    public string HideButtonText => IsHidden ? "恢复" : "隐藏";

    public string LastRefreshText
    {
        get => lastRefreshText;
        set => SetProperty(ref lastRefreshText, value);
    }

    public Visibility BatchVisibility
    {
        get => batchVisibility;
        set => SetProperty(ref batchVisibility, value);
    }
}

public sealed class QuotaWindowChip
{
    public QuotaWindowChip(string label, double? percent, SolidColorBrush meterBrush)
    {
        Label = label;
        Percent = percent;
        MeterBrush = meterBrush;
    }

    public string Label { get; }
    public double? Percent { get; }
    public double DisplayPercent => Percent ?? 0;
    public string PercentText => Percent.HasValue ? $"{Percent.Value:0}%" : "待刷新";
    public SolidColorBrush MeterBrush { get; }
}

public sealed class ProviderFilterChip
{
    public static ProviderFilterChip Create(string id, string label, int count, bool isSelected, SolidColorBrush accentBrush)
    {
        return new ProviderFilterChip
        {
            Id = id,
            Label = label,
            CountText = count.ToString(),
            AccentBrush = accentBrush,
            BackgroundBrush = isSelected ? BrushFactory.WithOpacity(accentBrush, 0.18) : BrushFactory.NeutralBackground,
            BorderBrush = isSelected ? BrushFactory.WithOpacity(accentBrush, 0.42) : BrushFactory.NeutralBorder,
            ForegroundBrush = isSelected ? accentBrush : BrushFactory.PrimaryText
        };
    }

    public string Id { get; private init; } = string.Empty;
    public string Label { get; private init; } = string.Empty;
    public string CountText { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = BrushFactory.Indigo;
    public SolidColorBrush BackgroundBrush { get; private init; } = BrushFactory.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = BrushFactory.NeutralBorder;
    public SolidColorBrush ForegroundBrush { get; private init; } = BrushFactory.PrimaryText;
}

public sealed class ProviderSummaryChip
{
    public static ProviderSummaryChip Create(string value, string label, string iconGlyph, SolidColorBrush accentBrush)
    {
        return new ProviderSummaryChip
        {
            Value = value,
            Label = label,
            IconGlyph = iconGlyph,
            AccentBrush = accentBrush,
            BackgroundBrush = BrushFactory.WithOpacity(accentBrush, 0.10),
            BorderBrush = BrushFactory.WithOpacity(accentBrush, 0.22)
        };
    }

    public string Value { get; private init; } = string.Empty;
    public string Label { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = BrushFactory.Indigo;
    public SolidColorBrush BackgroundBrush { get; private init; } = BrushFactory.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = BrushFactory.NeutralBorder;
}

public sealed class ConnectSourceOption
{
    public ConnectSourceOption(
        string providerId,
        string providerName,
        string providerInitials,
        string sourceDisplay,
        string connectInstruction,
        SolidColorBrush accentBrush,
        bool isDetected)
    {
        ProviderId = providerId;
        ProviderName = providerName;
        ProviderInitials = providerInitials;
        SourceDisplay = sourceDisplay;
        ConnectInstruction = connectInstruction;
        AccentBrush = accentBrush;
        BackgroundBrush = BrushFactory.WithOpacity(accentBrush, isDetected ? 0.12 : 0.06);
        BorderBrush = BrushFactory.WithOpacity(accentBrush, isDetected ? 0.32 : 0.18);
        StatusText = isDetected ? "已检测" : "可连接";
        StatusForegroundBrush = isDetected ? BrushFactory.Green : BrushFactory.Blue;
        StatusBackgroundBrush = BrushFactory.WithOpacity(StatusForegroundBrush, 0.12);
    }

    public string ProviderId { get; }
    public string ProviderName { get; }
    public string ProviderInitials { get; }
    public string SourceDisplay { get; }
    public string ConnectInstruction { get; }
    public string StatusText { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush BackgroundBrush { get; }
    public SolidColorBrush BorderBrush { get; }
    public SolidColorBrush StatusForegroundBrush { get; }
    public SolidColorBrush StatusBackgroundBrush { get; }
}

public abstract class NotifyModel : INotifyPropertyChanged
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

public static class BrushFactory
{
    public static SolidColorBrush Indigo { get; } = Create(94, 92, 230);
    public static SolidColorBrush Purple { get; } = Create(149, 89, 230);
    public static SolidColorBrush Blue { get; } = Create(52, 120, 246);
    public static SolidColorBrush Cyan { get; } = Create(8, 156, 196);
    public static SolidColorBrush Green { get; } = Create(31, 166, 89);
    public static SolidColorBrush Orange { get; } = Create(221, 132, 34);
    public static SolidColorBrush Red { get; } = Create(216, 64, 72);
    public static SolidColorBrush Gray { get; } = Create(112, 118, 128);
    public static SolidColorBrush PrimaryText { get; } = Create(235, 239, 245);
    public static SolidColorBrush NeutralBackground { get; } = Create(31, 35, 35, 0.92);
    public static SolidColorBrush NeutralBorder { get; } = Create(73, 82, 82, 0.86);

    public static SolidColorBrush MeterBrush(double percent)
    {
        return percent switch
        {
            >= 70 => Green,
            >= 35 => Orange,
            _ => Red
        };
    }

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
