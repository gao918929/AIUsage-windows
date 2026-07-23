using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AIUsage.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace AIUsage.Windows.Views;

public sealed partial class SubscriptionsPage : Page, INotifyPropertyChanged
{
    private readonly List<ProviderSourceItem> catalog;
    private readonly SourceSelectionStore selectionStore;
    private readonly HashSet<string> selectedSourceIds = new(StringComparer.Ordinal);
    private string searchText = string.Empty;
    private string? hoveredProviderId;
    private ProviderSourceItem? previewSource;
    private string statusMessage = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ProviderSourceItem> OfficialSources { get; } = new();
    public ObservableCollection<ProviderSourceItem> CostTrackingSources { get; } = new();

    public string SelectionSummaryText => $"已选 {selectedSourceIds.Count} 项";
    public string VisibleSourceCountText => $"显示 {VisibleSourceCount} 项";
    public string OfficialSourceCountText => $"{OfficialSources.Count} 个应用";
    public string CostTrackingSourceCountText => $"{CostTrackingSources.Count} 个应用";
    public bool CanSelectAllSources => catalog.Count > 0 && selectedSourceIds.Count < catalog.Count;
    public bool CanClearSelectedSources => selectedSourceIds.Count > 0;
    public bool CanSubmitSelectedSources => selectedSourceIds.Count > 0;
    public Visibility PreviewVisibility => PreviewSource is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility FilteredEmptyStateVisibility => VisibleSourceCount == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility OfficialSectionVisibility => OfficialSources.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CostTrackingSectionVisibility => CostTrackingSources.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    public ProviderSourceItem? PreviewSource
    {
        get => previewSource;
        private set
        {
            if (!ReferenceEquals(previewSource, value))
            {
                previewSource = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PreviewVisibility));
            }
        }
    }

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    private int VisibleSourceCount => OfficialSources.Count + CostTrackingSources.Count;

    public SubscriptionsPage()
    {
        InitializeComponent();

        catalog = CreateProviderCatalog().ToList();
        selectionStore = new SourceSelectionStore(WindowsAppPaths.Create());

        foreach (var providerId in selectionStore.Load().Where(IsKnownProviderId))
        {
            selectedSourceIds.Add(providerId);
        }

        ApplySelectionState();
        DataContext = this;
        ApplyFilters(InitialStatusMessage());
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        searchText = SearchBox.Text.Trim();
        ApplyFilters();
    }

    private void ToggleSelectAllSources(object sender, RoutedEventArgs e)
    {
        selectedSourceIds.Clear();
        foreach (var providerId in catalog.Select(item => item.ProviderId))
        {
            selectedSourceIds.Add(providerId);
        }

        ApplySelectionState();
        ApplyFilters($"已选 {selectedSourceIds.Count} 个来源。");
    }

    private void ClearSelectedSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        selectedSourceIds.Clear();
        ApplySelectionState();
        ApplyFilters("已清空当前选择。");
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        searchText = string.Empty;
        ApplyFilters("已清空搜索。");
    }

    private void SourceTileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string providerId } || !IsKnownProviderId(providerId))
        {
            return;
        }

        var source = catalog.First(item => item.ProviderId == providerId);
        if (selectedSourceIds.Contains(providerId))
        {
            selectedSourceIds.Remove(providerId);
            ApplySelectionState();
            ApplyFilters($"已取消选择 {source.ProviderName}。");
            return;
        }

        selectedSourceIds.Add(providerId);
        ApplySelectionState();
        ApplyFilters($"已选择 {source.ProviderName}。");
    }

    private void SourceTileButton_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string providerId } && IsKnownProviderId(providerId))
        {
            hoveredProviderId = providerId;
            RefreshPreview(FilteredSources().ToList());
        }
    }

    private void SourceTileButton_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string providerId } &&
            string.Equals(hoveredProviderId, providerId, StringComparison.Ordinal))
        {
            hoveredProviderId = null;
            RefreshPreview(FilteredSources().ToList());
        }
    }

    private void SubmitSelectedSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedSourceIds.Count == 0)
        {
            StatusMessage = "至少选择一个来源。";
            return;
        }

        var orderedSelection = catalog
            .Select(item => item.ProviderId)
            .Where(selectedSourceIds.Contains)
            .ToList();
        selectionStore.Save(orderedSelection);
        StatusMessage = $"已保存 {orderedSelection.Count} 个扫描来源；刷新仪表盘时只会扫描这些应用和来源。";
    }

    private void ApplyFilters(string? message = null)
    {
        var filtered = FilteredSources().ToList();
        ReplaceCollection(OfficialSources, filtered.Where(item => item.Kind == ProviderSourceKind.Official));
        ReplaceCollection(CostTrackingSources, filtered.Where(item => item.Kind == ProviderSourceKind.CostTracking));
        RefreshPreview(filtered);
        NotifyPickerStateChanged();

        StatusMessage = message ?? DefaultStatusMessage(filtered.Count);
    }

    private IEnumerable<ProviderSourceItem> FilteredSources()
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return catalog;
        }

        return catalog.Where(item =>
            item.ProviderName.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
            item.Summary.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
            item.ChannelLabel.Contains(searchText, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshPreview(IReadOnlyList<ProviderSourceItem> filtered)
    {
        PreviewSource = ResolvePreviewSource(filtered);
    }

    private ProviderSourceItem? ResolvePreviewSource(IReadOnlyList<ProviderSourceItem> filtered)
    {
        if (!string.IsNullOrWhiteSpace(hoveredProviderId))
        {
            var hovered = filtered.FirstOrDefault(item => item.ProviderId == hoveredProviderId);
            if (hovered is not null)
            {
                return hovered;
            }
        }

        return filtered.FirstOrDefault(item => selectedSourceIds.Contains(item.ProviderId))
            ?? filtered.FirstOrDefault();
    }

    private void ApplySelectionState()
    {
        foreach (var source in catalog)
        {
            source.IsSelected = selectedSourceIds.Contains(source.ProviderId);
        }
    }

    private string InitialStatusMessage()
    {
        return selectedSourceIds.Count == 0
            ? "请选择要扫描的来源；只有勾选的应用和来源会在刷新时被扫描。"
            : $"已载入 {selectedSourceIds.Count} 个已保存扫描来源。";
    }

    private string DefaultStatusMessage(int filteredCount)
    {
        if (filteredCount == 0)
        {
            return "没有匹配的应用；换一个关键词或清空当前筛选。";
        }

        return selectedSourceIds.Count == 0
            ? $"当前显示 {filteredCount} 个应用；请选择要加入扫描列表的来源。"
            : $"当前显示 {filteredCount} 个应用，已选 {selectedSourceIds.Count} 项。";
    }

    private bool IsKnownProviderId(string providerId)
    {
        return catalog.Any(item => string.Equals(item.ProviderId, providerId, StringComparison.Ordinal));
    }

    private void NotifyPickerStateChanged()
    {
        OnPropertyChanged(nameof(SelectionSummaryText));
        OnPropertyChanged(nameof(VisibleSourceCountText));
        OnPropertyChanged(nameof(OfficialSourceCountText));
        OnPropertyChanged(nameof(CostTrackingSourceCountText));
        OnPropertyChanged(nameof(CanSelectAllSources));
        OnPropertyChanged(nameof(CanClearSelectedSources));
        OnPropertyChanged(nameof(CanSubmitSelectedSources));
        OnPropertyChanged(nameof(FilteredEmptyStateVisibility));
        OnPropertyChanged(nameof(OfficialSectionVisibility));
        OnPropertyChanged(nameof(CostTrackingSectionVisibility));
        OnPropertyChanged(nameof(PreviewVisibility));
    }

    private static IReadOnlyList<ProviderSourceItem> CreateProviderCatalog()
    {
        return new[]
        {
            new ProviderSourceItem("codex", "Codex", "OpenAI 官方订阅窗口与配额", "cli", ProviderSourceKind.Official, "codex.png", BrushFactory.Indigo),
            new ProviderSourceItem("copilot", "Copilot", "GitHub Copilot 账号权益与高级通道", "ide", ProviderSourceKind.Official, "copilot.svg", BrushFactory.Blue),
            new ProviderSourceItem("cursor", "Cursor", "Cursor 会员额度与计划用量", "ide", ProviderSourceKind.Official, "cursor.svg", BrushFactory.Green),
            new ProviderSourceItem("antigravity", "Antigravity", "按模型拆分的 IDE 订阅配额", "ide", ProviderSourceKind.Official, "antigravity.png", BrushFactory.Cyan),
            new ProviderSourceItem("kiro", "Kiro", "来自 Kiro 应用账号的实时请求通道", "ide", ProviderSourceKind.Official, "kiro.svg", BrushFactory.Purple),
            new ProviderSourceItem("warp", "Warp", "Warp 请求余额与桌面应用额度", "ide", ProviderSourceKind.Official, "warp.png", BrushFactory.Pink),
            new ProviderSourceItem("gemini", "Gemini CLI", "Gemini CLI 项目配额与模型族窗口", "cli", ProviderSourceKind.Official, "gemini.png", BrushFactory.Teal),
            new ProviderSourceItem("kimi", "Kimi Code", "Kimi Code 订阅的本周用量与滚动频控窗口", "cli", ProviderSourceKind.Official, "kimi.svg", BrushFactory.Blue),
            new ProviderSourceItem("minimax", "MiniMax Token Plan", "MiniMax Token Plan 5 小时滚动与周窗口的订阅额度", "cli", ProviderSourceKind.Official, "minimax.svg", BrushFactory.Pink),
            new ProviderSourceItem("droid", "Droid", "以 token 为主的额度池与剩余额度", "cli", ProviderSourceKind.Official, "droid.png", BrushFactory.Yellow),
            new ProviderSourceItem("claude", "Claude", "Claude Gateway 记录的 Code、Desktop 与 Science 用量", "local", ProviderSourceKind.CostTracking, "claude.svg", BrushFactory.Orange),
            new ProviderSourceItem("codex-cost", "Codex", "Codex 代理费用账本与非代理 Token 用量", "local", ProviderSourceKind.CostTracking, "codex.png", BrushFactory.Indigo),
            new ProviderSourceItem("opencode", "OpenCode", "基于 OpenCode 本地会话的 Token 与费用账本", "local", ProviderSourceKind.CostTracking, "opencode.svg", BrushFactory.Teal)
        };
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

    private sealed class SourceSelectionStore
    {
        private const int CurrentVersion = 1;
        private const string FileName = "selected-provider-sources.json";

        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        };

        public SourceSelectionStore(WindowsAppPaths paths)
            : this(Path.Combine(paths.SettingsDirectory, FileName))
        {
        }

        public SourceSelectionStore(string storePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storePath);
            StorePath = storePath;
        }

        public string StorePath { get; }

        public IReadOnlyList<string> Load()
        {
            if (!File.Exists(StorePath))
            {
                return Array.Empty<string>();
            }

            try
            {
                var json = File.ReadAllText(StorePath);
                var file = JsonSerializer.Deserialize<SourceSelectionStoreFile>(json, JsonOptions);
                return file?.SelectedProviderIds is { } selectedProviderIds
                    ? selectedProviderIds
                    : Array.Empty<string>();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        public void Save(IEnumerable<string> providerIds)
        {
            var directory = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var file = new SourceSelectionStoreFile
            {
                Version = CurrentVersion,
                UpdatedAt = DateTimeOffset.UtcNow,
                SelectedProviderIds = providerIds
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList()
            };

            var json = JsonSerializer.Serialize(file, JsonOptions).ReplaceLineEndings(Environment.NewLine);
            var temporaryPath = StorePath + ".tmp";
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, StorePath, overwrite: true);
        }

        private sealed class SourceSelectionStoreFile
        {
            public int Version { get; set; } = CurrentVersion;
            public List<string> SelectedProviderIds { get; set; } = new();
            public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
        }
    }
}

public enum ProviderSourceKind
{
    Official,
    CostTracking
}

public sealed class ProviderSourceItem : NotifyModel
{
    private bool isSelected;

    public ProviderSourceItem(
        string providerId,
        string providerName,
        string summary,
        string channel,
        ProviderSourceKind kind,
        string iconAssetPath,
        SolidColorBrush accentBrush)
    {
        ProviderId = providerId;
        ProviderName = providerName;
        Summary = summary;
        Channel = channel;
        Kind = kind;
        IconAssetPath = iconAssetPath;
        AccentBrush = accentBrush;
        IconSource = CreateProviderIconSource(iconAssetPath);
        AccentSoftBrush = BrushFactory.WithOpacity(accentBrush, 0.10);
        AccentBorderBrush = BrushFactory.WithOpacity(accentBrush, 0.28);
        ChannelBackgroundBrush = BrushFactory.WithOpacity(accentBrush, 0.10);
        KindBrush = kind == ProviderSourceKind.Official ? BrushFactory.Gray : BrushFactory.Orange;
        KindBackgroundBrush = BrushFactory.WithOpacity(KindBrush, 0.10);
    }

    public string ProviderId { get; }
    public string ProviderName { get; }
    public string Summary { get; }
    public string Channel { get; }
    public ProviderSourceKind Kind { get; }
    public string IconAssetPath { get; }
    public ImageSource IconSource { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush AccentBorderBrush { get; }
    public SolidColorBrush ChannelBackgroundBrush { get; }
    public SolidColorBrush KindBrush { get; }
    public SolidColorBrush KindBackgroundBrush { get; }
    public string ChannelLabel => Channel switch
    {
        "ide" => "IDE",
        "local" => "本地",
        _ => "CLI"
    };

    public string KindLabel => Kind == ProviderSourceKind.Official ? "官方" : "本地";

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (SetProperty(ref isSelected, value))
            {
                OnPropertyChanged(nameof(SelectionGlyph));
                OnPropertyChanged(nameof(SelectionBrush));
                OnPropertyChanged(nameof(CardBackgroundBrush));
                OnPropertyChanged(nameof(CardBorderBrush));
            }
        }
    }

    public string SelectionGlyph => IsSelected ? "\uE73E" : "\uEA3A";
    public SolidColorBrush SelectionBrush => IsSelected ? AccentBrush : BrushFactory.Gray;
    public SolidColorBrush CardBackgroundBrush => IsSelected ? BrushFactory.WithOpacity(AccentBrush, 0.08) : BrushFactory.NeutralBackground;
    public SolidColorBrush CardBorderBrush => IsSelected ? BrushFactory.WithOpacity(AccentBrush, 0.90) : BrushFactory.NeutralBorder;

    private static ImageSource CreateProviderIconSource(string assetPath)
    {
        var uri = new Uri($"ms-appx:///Assets/ProviderIcons/{assetPath}");
        return assetPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            ? new SvgImageSource(uri)
            : new BitmapImage(uri);
    }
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
    public static SolidColorBrush Teal { get; } = Create(18, 158, 148);
    public static SolidColorBrush Green { get; } = Create(31, 166, 89);
    public static SolidColorBrush Yellow { get; } = Create(204, 151, 31);
    public static SolidColorBrush Orange { get; } = Create(221, 132, 34);
    public static SolidColorBrush Pink { get; } = Create(226, 22, 126);
    public static SolidColorBrush Red { get; } = Create(216, 64, 72);
    public static SolidColorBrush Gray { get; } = Create(112, 118, 128);
    public static SolidColorBrush PrimaryText { get; } = Create(31, 28, 26);
    public static SolidColorBrush NeutralBackground { get; } = Create(254, 253, 251, 0.96);
    public static SolidColorBrush NeutralBorder { get; } = Create(31, 28, 26, 0.12);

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
