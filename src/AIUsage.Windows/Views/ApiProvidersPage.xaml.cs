using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using AIUsage.Windows.Services;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace AIUsage.Windows.Views;

public sealed partial class ApiProvidersPage : Page, INotifyPropertyChanged
{
    private const string AllFilterId = "all";
    private readonly WindowsAppPaths appPaths;
    private readonly WindowsFeatureScanner featureScanner;
    private readonly WindowsFeatureStatus apiProviderStatus;
    private readonly ProviderRegistry providerRegistry;
    private readonly ApiProviderJsonStore apiProviderStore;
    private readonly ApiProviderDistributor apiProviderDistributor;
    private readonly List<ApiProviderCardModel> allProviders = new();
    private string selectedFilter = AllFilterId;
    private string searchText = string.Empty;
    private string statusMessage = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ApiProviderCardModel> VisibleProviders { get; } = new();
    public ObservableCollection<ApiProviderFilterChip> FilterChips { get; } = new();

    public string StorePath => apiProviderStore.StorePath;

    public string EmptyStateDetail =>
        $"新增配置会写入 Windows 本机 settings 目录。已扫描设置文件 {appPaths.SettingsFile} 与凭据文件 {appPaths.CredentialsFile}。";

    public Visibility EmptyStateVisibility => allProviders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public ApiProvidersPage()
    {
        appPaths = WindowsAppPaths.Create();
        featureScanner = new WindowsFeatureScanner(appPaths);
        apiProviderStatus = featureScanner.Scan(AppSectionId.ApiProviders);
        providerRegistry = ProviderRegistry.CreateDefault();
        apiProviderStore = new ApiProviderJsonStore(appPaths);
        apiProviderDistributor = new ApiProviderDistributor(appPaths);

        InitializeComponent();
        DataContext = this;

        ReloadProvidersFromStore(InitialStatusMessage());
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

    private async void NewProviderButton_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.Now;
        var draft = new ApiProviderRecord
        {
            Id = CreateProviderId(),
            Name = string.Empty,
            ApiFormat = ApiProviderFormats.OpenAIChatCompletions,
            CreatedAt = now,
            UpdatedAt = now
        };

        await ShowProviderEditorAsync(draft, isNew: true);
    }

    private async void ProviderActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ApiProviderCardModel provider, Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "sync":
                var syncResult = SyncProviderDistribution(provider);
                ApplyFilters($"{provider.DisplayName}：{syncResult.Message}");
                break;
            case "edit":
                await ShowProviderEditorAsync(provider);
                break;
            case "delete":
                apiProviderStore.Delete(provider.Id);
                apiProviderDistributor.HandleProviderDeletion(provider.Id);
                ReloadProvidersFromStore($"已从 {StorePath} 删除 {provider.DisplayName}。");
                break;
            case "copy-base":
                CopyToClipboard(provider.RawBaseUrl);
                StatusMessage = $"已复制 {provider.DisplayName} 的 Base URL。";
                break;
        }
    }

    private void TargetCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: ApiDistributionTarget target } checkBox)
        {
            return;
        }

        var provider = allProviders.FirstOrDefault(item => string.Equals(item.Id, target.ProviderId, StringComparison.OrdinalIgnoreCase));
        if (provider is null)
        {
            return;
        }

        provider.SetTargetSelection(target.TargetId, checkBox.IsChecked == true);
        var syncResult = SyncProviderDistribution(provider);
        ApplyFilters($"{provider.DisplayName}：{syncResult.Message}");
    }

    private async Task ShowProviderEditorAsync(ApiProviderCardModel provider)
    {
        var draft = provider.ToRecord();
        await ShowProviderEditorAsync(draft, isNew: false);
    }

    private async Task ShowProviderEditorAsync(ApiProviderRecord draft, bool isNew)
    {
        var nameBox = new TextBox
        {
            Header = "名称",
            PlaceholderText = "如：DeepSeek 官方",
            Text = draft.Name
        };
        var formatBox = CreateFormatComboBox(draft.ApiFormat);
        var baseUrlBox = new TextBox
        {
            Header = "Base URL",
            PlaceholderText = "输入上游 /v1 地址或本机网关地址",
            Text = draft.BaseUrl,
            FontFamily = new FontFamily("Cascadia Mono")
        };
        var apiKeyBox = new PasswordBox
        {
            Header = "访问密钥",
            Password = draft.ApiKey,
            PlaceholderText = "粘贴供应商访问密钥"
        };
        var defaultModelBox = new TextBox
        {
            Header = "默认模型",
            PlaceholderText = "留空时使用模型列表第一项",
            Text = draft.DefaultModel,
            FontFamily = new FontFamily("Cascadia Mono")
        };
        var modelBox = new TextBox
        {
            Header = "模型列表/价格",
            PlaceholderText = "每行：模型名, 输入价格/1M, 输出价格/1M, 币种",
            Text = FormatModelsForEditor(draft.Models),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = 112,
            FontFamily = new FontFamily("Cascadia Mono")
        };
        var errorText = new TextBlock
        {
            Foreground = BrushFactory.Red,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        var targetChecks = ApiProviderDistributionTargets.All
            .Select(targetId => new CheckBox
            {
                Content = ApiProviderDistributionTargets.DisplayName(targetId),
                Tag = targetId,
                IsChecked = draft.DistributionTargets.Any(target => string.Equals(target, targetId, StringComparison.OrdinalIgnoreCase))
            })
            .ToList();

        var targetPanel = new StackPanel { Spacing = 6 };
        targetPanel.Children.Add(new TextBlock
        {
            Text = "分发到",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        foreach (var check in targetChecks)
        {
            targetPanel.Children.Add(check);
        }

        void UpdateTargetAvailability()
        {
            var format = SelectedFormat(formatBox);
            foreach (var check in targetChecks)
            {
                var targetId = check.Tag as string ?? string.Empty;
                var supported = ApiProviderDistributionTargets.Supports(targetId, format);
                check.IsEnabled = supported;
                if (!supported)
                {
                    check.IsChecked = false;
                }

                ToolTipService.SetToolTip(
                    check,
                    supported
                        ? "保存后记录该目标的分发勾选状态。"
                        : ApiProviderDistributionTargets.IncompatibilityReason(targetId, format));
            }
        }

        formatBox.SelectionChanged += (_, _) => UpdateTargetAvailability();
        UpdateTargetAvailability();

        var contentPanel = new StackPanel { Spacing = 12, Width = 560 };
        contentPanel.Children.Add(new TextBlock
        {
            Text = $"JSON 存储：{StorePath}",
            TextWrapping = TextWrapping.Wrap,
            Foreground = BrushFactory.Gray
        });
        contentPanel.Children.Add(formatBox);
        contentPanel.Children.Add(nameBox);
        contentPanel.Children.Add(baseUrlBox);
        contentPanel.Children.Add(apiKeyBox);
        contentPanel.Children.Add(defaultModelBox);
        contentPanel.Children.Add(modelBox);
        contentPanel.Children.Add(targetPanel);
        contentPanel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = isNew ? "新建 API 提供商" : "编辑 API 提供商",
            PrimaryButtonText = "保存",
            SecondaryButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer
            {
                MaxHeight = 640,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = contentPanel
            }
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            try
            {
                draft.Name = nameBox.Text.Trim();
                draft.ApiFormat = SelectedFormat(formatBox);
                draft.BaseUrl = baseUrlBox.Text.Trim();
                draft.ApiKey = apiKeyBox.Password.Trim();
                draft.DefaultModel = defaultModelBox.Text.Trim();
                draft.Models = ParseModels(modelBox.Text);
                if (string.IsNullOrWhiteSpace(draft.BaseUrl) || draft.Models.Count == 0)
                {
                    args.Cancel = true;
                    errorText.Text = "需要填写 Base URL，并至少添加一个模型。";
                    errorText.Visibility = Visibility.Visible;
                    return;
                }

                draft.DistributionTargets = targetChecks
                    .Where(check => check.IsChecked == true && check.Tag is string)
                    .Select(check => (string)check.Tag)
                    .ToList();
                draft.UpdatedAt = DateTimeOffset.Now;
                if (draft.CreatedAt == default)
                {
                    draft.CreatedAt = draft.UpdatedAt;
                }

                var saved = apiProviderStore.Upsert(draft);
                var distributionResult = apiProviderDistributor.SetDistribution(saved, saved.DistributionTargets);
                if (isNew)
                {
                    selectedFilter = AllFilterId;
                    SearchBox.Text = string.Empty;
                    searchText = string.Empty;
                }

                ReloadProvidersFromStore($"已保存 {DisplayNameFor(saved)} 到 {StorePath}。{distributionResult.Message}");
            }
            catch (Exception ex)
            {
                args.Cancel = true;
                errorText.Text = $"保存失败：{ex.Message}";
                errorText.Visibility = Visibility.Visible;
            }
        };

        await dialog.ShowAsync();
    }

    private ApiProviderDistributionResult SyncProviderDistribution(ApiProviderCardModel provider)
    {
        var saved = apiProviderStore.Upsert(provider.ToRecord());
        var result = apiProviderDistributor.SetDistribution(saved, saved.DistributionTargets);
        provider.MarkDistributionResult(result);
        return result;
    }

    private void ReloadProvidersFromStore(string? message = null)
    {
        allProviders.Clear();
        allProviders.AddRange(LoadProviders(appPaths, apiProviderStatus, providerRegistry, apiProviderStore));
        ApplyFilters(message);
        OnPropertyChanged(nameof(EmptyStateVisibility));
        OnPropertyChanged(nameof(EmptyStateDetail));
        OnPropertyChanged(nameof(StorePath));
    }

    private void ApplyFilters(string? message = null)
    {
        var filtered = allProviders
            .Where(MatchesSearch)
            .Where(MatchesFilter)
            .ToList();

        ReplaceCollection(VisibleProviders, filtered);
        RebuildFilterChips();

        StatusMessage = message ?? DefaultStatusMessage(filtered.Count);
        OnPropertyChanged(nameof(EmptyStateVisibility));
    }

    private bool MatchesSearch(ApiProviderCardModel provider)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return provider.DisplayName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || provider.RawBaseUrl.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || provider.DefaultModel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || provider.SourceDetail.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || provider.FormatBadge.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || provider.PriceSummary.Contains(searchText, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesFilter(ApiProviderCardModel provider)
    {
        return selectedFilter switch
        {
            "distributed" => provider.IsDistributed,
            "idle" => !provider.IsDistributed,
            _ => true
        };
    }

    private void RebuildFilterChips()
    {
        var distributedCount = allProviders.Count(provider => provider.IsDistributed);
        var idleCount = allProviders.Count - distributedCount;
        var chips = new[]
        {
            ApiProviderFilterChip.Create(AllFilterId, "提供商", allProviders.Count, "\uE7B8", selectedFilter == AllFilterId, BrushFactory.Indigo),
            ApiProviderFilterChip.Create("distributed", "已分发", distributedCount, "\uE8D4", selectedFilter == "distributed", BrushFactory.Green),
            ApiProviderFilterChip.Create("idle", "未分发", idleCount, "\uEA3A", selectedFilter == "idle", BrushFactory.Gray)
        };

        ReplaceCollection(FilterChips, chips);
    }

    private string InitialStatusMessage()
    {
        var registryLinkCount = providerRegistry.Providers.Count(provider => provider.Kind == ProviderKind.Link);
        return apiProviderStore.Load().Count == 0
            ? $"本机未发现 API 提供商配置；将使用 {registryLinkCount} 种默认 API 格式创建新配置。JSON 存储：{StorePath}"
            : $"已从本机 JSON store 载入 API 提供商；路径：{StorePath}";
    }

    private string DefaultStatusMessage(int filteredCount)
    {
        if (allProviders.Count == 0)
        {
            return $"本机未发现 API 提供商配置；JSON 存储路径：{StorePath}";
        }

        return filteredCount == 0
            ? "没有匹配的 API 提供商；换一个关键词或筛选即可继续查找。"
            : $"当前显示 {filteredCount} 个 API 提供商；配置来自 {StorePath}。";
    }

    private static List<ApiProviderCardModel> LoadProviders(
        WindowsAppPaths paths,
        WindowsFeatureStatus status,
        ProviderRegistry registry,
        ApiProviderJsonStore store)
    {
        var registryLinkCount = registry.Providers.Count(provider => provider.Kind == ProviderKind.Link);
        return store.Load()
            .Select(provider => ApiProviderCardModel.Create(
                provider,
                store.StorePath,
                paths,
                status,
                registryLinkCount))
            .ToList();
    }

    private static ComboBox CreateFormatComboBox(string selectedFormat)
    {
        var comboBox = new ComboBox
        {
            Header = "接口格式",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 320
        };

        comboBox.Items.Add(new ComboBoxItem
        {
            Content = "OpenAI Chat Completions",
            Tag = ApiProviderFormats.OpenAIChatCompletions
        });
        comboBox.Items.Add(new ComboBoxItem
        {
            Content = "Anthropic Messages",
            Tag = ApiProviderFormats.Anthropic
        });
        comboBox.Items.Add(new ComboBoxItem
        {
            Content = "OpenAI Responses",
            Tag = ApiProviderFormats.OpenAIResponses
        });

        var normalized = ApiProviderFormats.Normalize(selectedFormat);
        for (var index = 0; index < comboBox.Items.Count; index++)
        {
            if (comboBox.Items[index] is ComboBoxItem { Tag: string tag } &&
                string.Equals(tag, normalized, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedIndex = index;
                break;
            }
        }

        if (comboBox.SelectedIndex < 0)
        {
            comboBox.SelectedIndex = 0;
        }

        return comboBox;
    }

    private static string SelectedFormat(ComboBox comboBox) =>
        comboBox.SelectedItem is ComboBoxItem { Tag: string tag }
            ? ApiProviderFormats.Normalize(tag)
            : ApiProviderFormats.OpenAIChatCompletions;

    private static string FormatModelsForEditor(IEnumerable<ApiProviderModelPrice> models) =>
        string.Join(Environment.NewLine, models.Select(model =>
            string.Join(", ", new[]
            {
                model.Name,
                FormatDecimal(model.InputPerMillion),
                FormatDecimal(model.OutputPerMillion),
                string.IsNullOrWhiteSpace(model.Currency) ? "USD" : model.Currency
            })));

    private static List<ApiProviderModelPrice> ParseModels(string text)
    {
        var models = new List<ApiProviderModelPrice>();
        foreach (var rawLine in text.Replace('，', ',').Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            var name = parts.ElementAtOrDefault(0) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            models.Add(new ApiProviderModelPrice
            {
                Name = name,
                InputPerMillion = ParseDecimal(parts.ElementAtOrDefault(1)),
                OutputPerMillion = ParseDecimal(parts.ElementAtOrDefault(2)),
                Currency = string.IsNullOrWhiteSpace(parts.ElementAtOrDefault(3)) ? "USD" : parts[3].Trim()
            });
        }

        return models;
    }

    private static decimal ParseDecimal(string? value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Max(0m, parsed)
            : 0m;

    private static string FormatDecimal(decimal value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string CreateProviderId() =>
        $"custom-api-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}";

    private static string DisplayNameFor(ApiProviderRecord provider)
    {
        if (!string.IsNullOrWhiteSpace(provider.Name))
        {
            return provider.Name.Trim();
        }

        if (Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host;
        }

        return "未命名 API 提供商";
    }

    private static void CopyToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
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
}

public sealed class ApiProviderCardModel : NotifyModel
{
    private readonly string storePath;
    private readonly WindowsAppPaths paths;
    private readonly WindowsFeatureStatus status;
    private readonly int registryLinkCount;
    private ApiProviderRecord record;
    private string lastSyncText;
    private string syncGlyph = "\uE72C";
    private SolidColorBrush syncGlyphBrush = BrushFactory.Gray;

    private ApiProviderCardModel(
        ApiProviderRecord record,
        string storePath,
        WindowsAppPaths paths,
        WindowsFeatureStatus status,
        int registryLinkCount)
    {
        this.record = record.Clone();
        this.storePath = storePath;
        this.paths = paths;
        this.status = status;
        this.registryLinkCount = registryLinkCount;
        lastSyncText = SavedTimeText(record.UpdatedAt);
        FormatBrush = BrushFor(record.ApiFormat);
        FormatBackgroundBrush = BrushFactory.WithOpacity(FormatBrush, 0.13);
        CardBorderBrush = BrushFactory.WithOpacity(FormatBrush, 0.22);
        DistributionTargets = new ObservableCollection<ApiDistributionTarget>(
            ApiProviderDistributionTargets.All.Select(targetId => ApiDistributionTarget.Create(
                Id,
                targetId,
                record.DistributionTargets.Any(target => string.Equals(target, targetId, StringComparison.OrdinalIgnoreCase)),
                ApiProviderDistributionTargets.Supports(targetId, record.ApiFormat),
                record.ApiFormat)));
    }

    public string Id => record.Id;
    public string DisplayName => DisplayNameForRecord(record);
    public string FormatBadge => ApiProviderFormats.BadgeName(record.ApiFormat);
    public string RawBaseUrl => record.BaseUrl;
    public string BaseUrl => HasBaseUrl ? record.BaseUrl : "未配置 Base URL";
    public bool HasBaseUrl => !string.IsNullOrWhiteSpace(record.BaseUrl);
    public string CopyBaseToolTip => HasBaseUrl ? "复制 Base URL" : "尚未配置 Base URL";
    public int ModelCount => record.Models.Count;
    public string DefaultModel => string.IsNullOrWhiteSpace(record.DefaultModel) ? "未配置默认模型" : record.DefaultModel;
    public string ApiKeyStatus => string.IsNullOrWhiteSpace(record.CredentialId) ? "访问密钥：未保存" : "访问密钥：已保存到 Windows 受保护凭据";
    public string PriceSummary => BuildPriceSummary(record.Models);
    public string SourceDetail => BuildSourceDetail();
    public SolidColorBrush FormatBrush { get; }
    public SolidColorBrush FormatBackgroundBrush { get; }
    public ObservableCollection<ApiDistributionTarget> DistributionTargets { get; }
    public SolidColorBrush CardBorderBrush { get; }
    public SolidColorBrush DefaultModelBrush => BrushFactory.Orange;
    public SolidColorBrush DeleteBrush => BrushFactory.Red;
    public string ModelCountText => $"{ModelCount} 个模型";
    public bool IsDistributed => DistributionTargets.Any(target => target.IsSelected);
    public bool CanSync => IsDistributed;
    public string TargetSummary => IsDistributed
        ? string.Join("、", DistributionTargets.Where(target => target.IsSelected).Select(target => target.DisplayName))
        : "未分发";
    public string SyncToolTip => IsDistributed ? "同步到已勾选的目标配置" : "未勾选分发目标";

    public string LastSyncText
    {
        get => lastSyncText;
        private set => SetProperty(ref lastSyncText, value);
    }

    public string SyncGlyph
    {
        get => syncGlyph;
        private set => SetProperty(ref syncGlyph, value);
    }

    public SolidColorBrush SyncGlyphBrush
    {
        get => syncGlyphBrush;
        private set => SetProperty(ref syncGlyphBrush, value);
    }

    public static ApiProviderCardModel Create(
        ApiProviderRecord record,
        string storePath,
        WindowsAppPaths paths,
        WindowsFeatureStatus status,
        int registryLinkCount) =>
        new(record, storePath, paths, status, registryLinkCount);

    public ApiProviderRecord ToRecord()
    {
        var clone = record.Clone();
        clone.DistributionTargets = DistributionTargets
            .Where(target => target.IsSelected)
            .Select(target => target.TargetId)
            .ToList();
        clone.UpdatedAt = DateTimeOffset.Now;
        return clone;
    }

    public void SetTargetSelection(string targetId, bool isSelected)
    {
        var target = DistributionTargets.FirstOrDefault(item => string.Equals(item.TargetId, targetId, StringComparison.OrdinalIgnoreCase));
        if (target is null || !target.IsEnabled)
        {
            return;
        }

        target.SetSelected(isSelected);
        record.DistributionTargets = DistributionTargets
            .Where(item => item.IsSelected)
            .Select(item => item.TargetId)
            .ToList();
        record.UpdatedAt = DateTimeOffset.Now;
        LastSyncText = SavedTimeText(record.UpdatedAt);
        OnProviderStateChanged();
    }

    public void MarkDistributionResult(ApiProviderDistributionResult result)
    {
        record.UpdatedAt = DateTimeOffset.Now;
        LastSyncText = result.Succeeded ? "已同步分发" : "同步失败";
        SyncGlyph = result.Succeeded ? "\uE73E" : "\uE711";
        SyncGlyphBrush = result.Succeeded ? BrushFactory.Green : BrushFactory.Red;
    }

    private void OnProviderStateChanged()
    {
        OnPropertyChanged(nameof(IsDistributed));
        OnPropertyChanged(nameof(CanSync));
        OnPropertyChanged(nameof(TargetSummary));
        OnPropertyChanged(nameof(SyncToolTip));
    }

    private string BuildSourceDetail()
    {
        var scanSummary = string.Join("；", status.PathChecks.Select(check => $"{check.Label}{check.StateText}"));
        return $"JSON：{storePath} · 设置目录：{paths.SettingsDirectory} · Registry 默认格式 {registryLinkCount} 种 · {scanSummary}";
    }

    private static string DisplayNameForRecord(ApiProviderRecord provider)
    {
        if (!string.IsNullOrWhiteSpace(provider.Name))
        {
            return provider.Name.Trim();
        }

        if (Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host;
        }

        return "未命名 API 提供商";
    }

    private static string BuildPriceSummary(IReadOnlyList<ApiProviderModelPrice> models)
    {
        if (models.Count == 0)
        {
            return "未配置模型价格";
        }

        var first = models[0];
        var moreText = models.Count > 1 ? $"，另 {models.Count - 1} 个" : string.Empty;
        return $"{first.Name} · 输入 {FormatPrice(first.InputPerMillion, first.Currency)}/1M 输出 {FormatPrice(first.OutputPerMillion, first.Currency)}/1M{moreText}";
    }

    private static string FormatPrice(decimal value, string currency)
    {
        var symbol = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase) ? "$" : $"{currency} ";
        return $"{symbol}{value.ToString("0.####", CultureInfo.InvariantCulture)}";
    }

    private static string SavedTimeText(DateTimeOffset updatedAt) =>
        $"已保存 {updatedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.CurrentCulture)}";

    private static SolidColorBrush BrushFor(string format) =>
        ApiProviderFormats.Normalize(format) switch
        {
            ApiProviderFormats.Anthropic => BrushFactory.Orange,
            ApiProviderFormats.OpenAIResponses => BrushFactory.Indigo,
            _ => BrushFactory.Green
        };
}

public sealed class ApiDistributionTarget : NotifyModel
{
    private bool isSelected;

    private ApiDistributionTarget(
        string providerId,
        string targetId,
        bool isSelected,
        bool isEnabled,
        string toolTip)
    {
        ProviderId = providerId;
        TargetId = targetId;
        this.isSelected = isSelected;
        IsEnabled = isEnabled;
        ToolTip = toolTip;
    }

    public string ProviderId { get; }
    public string TargetId { get; }
    public string DisplayName => ApiProviderDistributionTargets.DisplayName(TargetId);
    public bool IsEnabled { get; }
    public string ToolTip { get; }

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    public static ApiDistributionTarget Create(
        string providerId,
        string targetId,
        bool isSelected,
        bool isEnabled,
        string format) =>
        new(
            providerId,
            targetId,
            isSelected && isEnabled,
            isEnabled,
            isEnabled
                ? "勾选后保存到本机 JSON store。"
                : ApiProviderDistributionTargets.IncompatibilityReason(targetId, format));

    public void SetSelected(bool selected)
    {
        IsSelected = IsEnabled && selected;
    }
}

public sealed class ApiProviderFilterChip
{
    public static ApiProviderFilterChip Create(string id, string label, int value, string iconGlyph, bool isSelected, SolidColorBrush accentBrush)
    {
        return new ApiProviderFilterChip
        {
            Id = id,
            Label = label,
            Value = value.ToString(),
            IconGlyph = iconGlyph,
            AccentBrush = accentBrush,
            BackgroundBrush = isSelected ? BrushFactory.WithOpacity(accentBrush, 0.18) : BrushFactory.NeutralBackground,
            BorderBrush = isSelected ? BrushFactory.WithOpacity(accentBrush, 0.42) : BrushFactory.NeutralBorder,
            ForegroundBrush = isSelected ? accentBrush : BrushFactory.PrimaryText
        };
    }

    public string Id { get; private init; } = string.Empty;
    public string Label { get; private init; } = string.Empty;
    public string Value { get; private init; } = string.Empty;
    public string IconGlyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = BrushFactory.Indigo;
    public SolidColorBrush BackgroundBrush { get; private init; } = BrushFactory.NeutralBackground;
    public SolidColorBrush BorderBrush { get; private init; } = BrushFactory.NeutralBorder;
    public SolidColorBrush ForegroundBrush { get; private init; } = BrushFactory.PrimaryText;
}
