using AIUsage.Core.Models;
using AIUsage.Core.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace AIUsage.Windows.Views;

public sealed partial class OpenCodeProxyPage : Page, INotifyPropertyChanged
{
    private const string OpenAICompatibleProtocol = "OpenAI 兼容";
    private const string AnthropicProtocol = "Anthropic";
    private const string ResponsesProtocol = "Responses";
    private const string OpenCodeNodeStoreFileName = "aiusage-opencode-nodes.json";
    private const string OpenCodeClientKeyEnvironmentVariable = "AIUSAGE_OPENCODE_API_KEY";

    private static readonly JsonSerializerOptions NodeStoreJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly HttpClient LatencyHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private readonly List<OpenCodeNodeCardModel> allNodes = new();
    private readonly string settingsDirectory;
    private readonly string runtimeRoot;
    private readonly string openCodeConfigRoot;
    private bool suppressUiEvents = true;
    private string searchText = string.Empty;
    private string statusMessage = "OpenCode 节点库准备读取本机配置。";
    private string configSyncText = "节点库将优先读取本机 JSON；应用配置时仍写入 OpenCode 的 opencode.json。";
    private bool globalProxyEnabled;
    private bool allowLanBinding;
    private double globalProxyPort = 14401;
    private string globalVirtualModel = "opencode/global-auto";
    private string selectedProtocol = OpenAICompatibleProtocol;
    private OpenCodeNodeCardModel? selectedGlobalNode;
    private OpenCodeNodeCardModel? selectedNode;
    private int customNodeSerial = 1;
    private string? loadedSelectedNodeId;
    private string? loadedSelectedGlobalNodeId;
    private string localClientKey = CreateLocalClientKey();

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<OpenCodeNodeCardModel> VisibleNodes { get; } = new();
    public ObservableCollection<OpenCodeNodeCardModel> GlobalNodeChoices { get; } = new();
    public ObservableCollection<OpenCodeOverviewStat> OverviewStats { get; } = new();
    public ObservableCollection<OpenCodeDetailStat> SelectedNodeStats { get; } = new();
    public ObservableCollection<OpenCodeModelMappingItem> SelectedModelMappings { get; } = new();
    public ObservableCollection<OpenCodeRecentRequestItem> RecentRequests { get; } = new();
    public ObservableCollection<string> ProtocolOptions { get; } = new(new[]
    {
        OpenAICompatibleProtocol,
        AnthropicProtocol,
        ResponsesProtocol
    });

    public OpenCodeProxyPage()
    {
        var appPaths = WindowsAppPaths.Create();
        settingsDirectory = appPaths.SettingsDirectory;
        (_, _, _, _, _, _, runtimeRoot, _, _, _, openCodeConfigRoot) = appPaths;

        InitializeComponent();
        DataContext = this;

        var loadMessage = LoadOpenCodeNodeStore();

        selectedNode = allNodes.FirstOrDefault(node => node.Id == loadedSelectedNodeId)
            ?? allNodes.FirstOrDefault(node => node.IsChosen)
            ?? allNodes.FirstOrDefault();
        if (selectedNode is not null)
        {
            selectedNode.IsExpanded = true;
            selectedProtocol = selectedNode.ProtocolOption;
        }

        selectedGlobalNode = allNodes.FirstOrDefault(node => node.Id == loadedSelectedGlobalNodeId)
            ?? selectedNode;

        RefreshGlobalNodeChoices();
        ApplyFilters(loadMessage);
        suppressUiEvents = false;
    }

    public SolidColorBrush BrandBrush => OpenCodeBrushes.Brand;
    public SolidColorBrush BrandSoftBrush => OpenCodeBrushes.WithOpacity(OpenCodeBrushes.Brand, 0.14);
    public SolidColorBrush SyncBorderBrush => OpenCodeBrushes.WithOpacity(OpenCodeBrushes.Brand, 0.28);
    public SolidColorBrush SyncBackgroundBrush => OpenCodeBrushes.WithOpacity(OpenCodeBrushes.Brand, 0.08);

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public string ConfigSyncText
    {
        get => configSyncText;
        private set => SetProperty(ref configSyncText, value);
    }

    public bool GlobalProxyEnabled
    {
        get => globalProxyEnabled;
        set
        {
            if (SetProperty(ref globalProxyEnabled, value))
            {
                RaiseGlobalProxyProperties();
                RebuildOverviewStats();
            }
        }
    }

    public bool AllowLanBinding
    {
        get => allowLanBinding;
        set
        {
            if (SetProperty(ref allowLanBinding, value))
            {
                RaiseGlobalProxyProperties();
            }
        }
    }

    public double GlobalProxyPort
    {
        get => globalProxyPort;
        set
        {
            var normalized = double.IsNaN(value)
                ? 14401
                : Math.Clamp(Math.Round(value), 1024, 65535);

            if (SetProperty(ref globalProxyPort, normalized))
            {
                RaiseGlobalProxyProperties();
            }
        }
    }

    public string GlobalVirtualModel
    {
        get => globalVirtualModel;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? "opencode/global-auto" : value.Trim();
            if (SetProperty(ref globalVirtualModel, next))
            {
                RaiseGlobalProxyProperties();
            }
        }
    }

    public string SelectedProtocol
    {
        get => selectedProtocol;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && SetProperty(ref selectedProtocol, value))
            {
                RefreshGlobalNodeChoices();
                RaiseGlobalProxyProperties();
            }
        }
    }

    public OpenCodeNodeCardModel? SelectedGlobalNode
    {
        get => selectedGlobalNode;
        set
        {
            if (value is not null && SetProperty(ref selectedGlobalNode, value))
            {
                RaiseGlobalProxyProperties();
            }
        }
    }

    public string ChosenNodeText
    {
        get
        {
            var active = allNodes.FirstOrDefault(node => node.IsChosen);
            return active is null ? "未接入" : $"已接入 {active.Name}";
        }
    }

    public string NodeListTitle => $"节点列表 · {VisibleNodes.Count}/{allNodes.Count}";
    public Visibility EmptyNodesVisibility => VisibleNodes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public string GlobalProxySummary
    {
        get
        {
            var nodeName = SelectedGlobalNode?.Name ?? "未选择节点";
            var scope = AllowLanBinding ? "局域网可访问" : "仅本机访问";
            return GlobalProxyEnabled
                ? $"固定入口 http://{GlobalBindHost}:{GlobalProxyPort:0}/v1 正在按 {SelectedProtocol} 转发到 {nodeName}；{scope}。"
                : $"全局代理已关闭；节点库仍可单独复制配置或仅启动本机代理。当前预设端口 {GlobalProxyPort:0}。";
        }
    }

    public string GlobalProxyConfigLine =>
        $"opencode.json: provider=aiusage-opencode-global, baseURL=http://{GlobalBindHost}:{GlobalProxyPort:0}/v1, model={GlobalVirtualModel}";

    public string SelectedNodeSubtitle
    {
        get
        {
            if (selectedNode is null)
            {
                return "选择一个节点后查看请求、费用、缓存和延迟明细。";
            }

            return $"{selectedNode.Name} · {selectedNode.ProtocolBadge} · {selectedNode.AvailabilityText}";
        }
    }

    public string RecentRequestSummary
    {
        get
        {
            if (selectedNode is null)
            {
                return "最近请求会按节点归因展示。";
            }

            return $"{selectedNode.RecentRequests.Count} 条本地记录 · {selectedNode.SuccessRateText} 成功率";
        }
    }

    private string GlobalBindHost => AllowLanBinding ? "0.0.0.0" : "127.0.0.1";
    private string RuntimeExecutablePath => Path.Combine(runtimeRoot, "cliproxyapi.exe");
    private string OpenCodeConfigPath => Path.Combine(openCodeConfigRoot, "opencode.json");
    private string OpenCodeConfigBackupPath => Path.Combine(openCodeConfigRoot, "opencode.json.aiusage.bak");
    private string OpenCodeNodeStorePath => Path.Combine(settingsDirectory, OpenCodeNodeStoreFileName);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        searchText = SearchBox.Text.Trim();
        ApplyFilters();
    }

    private async void RefreshLatencyButton_Click(object sender, RoutedEventArgs e)
    {
        var targets = VisibleNodes.Count == 0 ? allNodes : VisibleNodes.ToList();
        StatusMessage = $"正在检测 {targets.Count} 个 OpenCode 节点的 HTTP 连通性...";
        foreach (var node in targets)
        {
            await RefreshNodeLatencyAsync(node);
        }

        ApplyFilters($"已完成 {targets.Count} 个节点的真实 HTTP 延迟检测 · {DateTime.Now:HH:mm:ss}");
    }

    private async void SyncCCSwitchButton_Click(object sender, RoutedEventArgs e)
    {
        var existing = allNodes.FirstOrDefault(node => node.Id == "ccswitch-opencode");
        if (existing is null)
        {
            existing = OpenCodeNodeCardModel.Create(
                "ccswitch-opencode",
                "cc-switch 镜像",
                "http://127.0.0.1:14409/v1",
                OpenAICompatibleProtocol,
                "OpenAI 聊天 · 本机代理",
                "从 cc-switch 镜像来的 OpenCode provider，可重复同步更新同一节点。",
                "ccswitch-opencode",
                14409,
                OpenCodeBrushes.Blue,
                new[] { "gpt-4.1", "gpt-4.1-mini", "deepseek-r1" },
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                "cc-switch · 本机同步");
            allNodes.Insert(0, existing);
            existing.PropertyChanged += Node_PropertyChanged;
        }
        else
        {
            existing.MarkCCSwitchSynced();
            await RefreshNodeLatencyAsync(existing);
        }

        SelectNode(existing);
        SelectedProtocol = existing.ProtocolOption;
        SelectedGlobalNode = existing;
        ConfigSyncText = $"已从 cc-switch 同步 {existing.Name}；配置块会沿用 provider id {existing.ManagedProviderId}，重复同步会更新同一节点。";
        ApplyFilters($"cc-switch 同步完成：{existing.Name} 已可用于 OpenCode 全局代理。");
        SaveOpenCodeNodeStore();
    }

    private void AddNodeButton_Click(object sender, RoutedEventArgs e)
    {
        var serial = customNodeSerial++;
        var node = OpenCodeNodeCardModel.Create(
            $"custom-opencode-{serial}",
            $"OpenCode 本机节点 {serial}",
            $"http://127.0.0.1:{14420 + serial}/v1",
            serial % 3 == 0 ? ResponsesProtocol : OpenAICompatibleProtocol,
            serial % 3 == 0 ? "Responses · 本机代理" : "OpenAI 聊天 · 本机入口",
            "新节点已加入本地列表，可继续设置模型、复制配置或接入全局代理。",
            $"aiusage-opencode-edge-{serial}",
            14420 + serial,
            serial % 2 == 0 ? OpenCodeBrushes.Purple : OpenCodeBrushes.Green,
            serial % 3 == 0
                ? new[] { "gpt-4.1-mini", "gpt-4o-mini" }
                : new[] { "gpt-4.1-mini", "qwen3-coder", "deepseek-chat" },
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            "本地新增 · 刚刚");

        allNodes.Insert(0, node);
        node.PropertyChanged += Node_PropertyChanged;
        SearchBox.Text = string.Empty;
        searchText = string.Empty;
        SelectNode(node);
        SelectedProtocol = node.ProtocolOption;
        SelectedGlobalNode = node;
        ApplyFilters($"{node.Name} 已加入 OpenCode 节点库，可立即测试延迟或复制配置。");
        SaveOpenCodeNodeStore();
    }

    private void CopyCurrentConfigButton_Click(object sender, RoutedEventArgs e)
    {
        var node = SelectedGlobalNode ?? selectedNode ?? allNodes.FirstOrDefault();
        if (node is null)
        {
            StatusMessage = "当前没有可复制的 OpenCode 节点配置。";
            return;
        }

        CopyToClipboard(GlobalProxyEnabled ? BuildGlobalProxyConfigSnippet(node) : BuildNodeConfigSnippet(node));
        StatusMessage = GlobalProxyEnabled
            ? $"已复制全局代理配置，固定入口指向 {node.Name}。"
            : $"已复制 {node.Name} 的独立 OpenCode 配置。";
    }

    private async void ApplyGlobalProxyButton_Click(object sender, RoutedEventArgs e)
    {
        var node = SelectedGlobalNode ?? selectedNode;
        if (node is null)
        {
            StatusMessage = "请先选择一个可用于全局代理的 OpenCode 节点。";
            return;
        }

        try
        {
            GlobalProxyEnabled = true;
            ActivateNode(node);
            await ApplyOpenCodeConfigAsync(node);
            SaveOpenCodeNodeStore();
            ConfigSyncText = $"opencode.json 已指向 http://{GlobalBindHost}:{GlobalProxyPort:0}/v1；请求会被映射到 {node.DefaultModel}。";
            StatusMessage = $"全局代理已应用，当前 OpenCode 路由为 {node.Name}，已写入 {DisplayPath(OpenCodeConfigPath)}。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"写入 {DisplayPath(OpenCodeConfigPath)} 失败：{ex.Message}";
        }
    }

    private async void GlobalProxy_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        try
        {
            if (GlobalProxyEnabled && SelectedGlobalNode is not null)
            {
                ActivateNode(SelectedGlobalNode);
                await ApplyOpenCodeConfigAsync(SelectedGlobalNode);
                SaveOpenCodeNodeStore();
                ConfigSyncText = $"全局代理接管已开启；opencode.json 使用固定 provider，节点热切换到 {SelectedGlobalNode.Name}。";
                StatusMessage = $"全局代理已启用，端口 {GlobalProxyPort:0}，配置位于 {DisplayPath(OpenCodeConfigPath)}。";
            }
            else
            {
                var restored = await RestoreOpenCodeConfigAsync();
                SaveOpenCodeNodeStore();
                ConfigSyncText = restored
                    ? $"全局代理接管已关闭；已恢复 {DisplayPath(OpenCodeConfigPath)}。"
                    : $"全局代理接管已关闭；未找到 {DisplayPath(OpenCodeConfigBackupPath)}。";
                StatusMessage = "全局代理已关闭；现有节点不会从列表中移除。";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"OpenCode 全局代理配置失败：{ex.Message}";
        }
    }

    private void ProtocolSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        RefreshGlobalNodeChoices();
        SaveOpenCodeNodeStore();
        StatusMessage = $"全局代理接口已切换为 {SelectedProtocol}，可选节点已按 wire 格式过滤。";
    }

    private async void SelectedGlobalNode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents || sender is not ComboBox { SelectedItem: OpenCodeNodeCardModel node })
        {
            return;
        }

        SelectedGlobalNode = node;
        SelectNode(node);
        SaveOpenCodeNodeStore();
        if (GlobalProxyEnabled)
        {
            try
            {
                ActivateNode(node);
                await ApplyOpenCodeConfigAsync(node);
                SaveOpenCodeNodeStore();
                StatusMessage = $"全局代理已热切换到 {node.Name}，{DisplayPath(OpenCodeConfigPath)} 已更新。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"切换 OpenCode 节点失败：{ex.Message}";
            }
        }
        else
        {
            StatusMessage = $"已选择 {node.Name}；启用全局代理后会使用该节点。";
        }
    }

    private void GlobalPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (suppressUiEvents)
        {
            return;
        }

        StatusMessage = $"全局代理端口已设为 {GlobalProxyPort:0}。";
        SaveOpenCodeNodeStore();
    }

    private void GlobalModelText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        StatusMessage = $"OpenCode 固定模型名已设为 {GlobalVirtualModel}。";
        SaveOpenCodeNodeStore();
    }

    private void GlobalLan_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        StatusMessage = AllowLanBinding
            ? "全局代理已允许局域网访问，请确认本机防火墙策略。"
            : "全局代理已限制为 127.0.0.1 本机访问。";
        SaveOpenCodeNodeStore();
    }

    private async void NodeChosen_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents || sender is not ToggleSwitch { DataContext: OpenCodeNodeCardModel node })
        {
            return;
        }

        if (node.IsChosen)
        {
            try
            {
                ActivateNode(node);
                if (node.ProtocolOption != SelectedProtocol)
                {
                    SelectedProtocol = node.ProtocolOption;
                }

                SelectedGlobalNode = node;
                GlobalProxyEnabled = true;
                await ApplyOpenCodeConfigAsync(node);
                SaveOpenCodeNodeStore();
                StatusMessage = $"{node.Name} 已接入 OpenCode；opencode.json 会使用 {node.ManagedProviderId}，配置已写入 {DisplayPath(OpenCodeConfigPath)}。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"启用 {node.Name} 失败：{ex.Message}";
            }
        }
        else if (!allNodes.Any(item => item.IsChosen))
        {
            try
            {
                GlobalProxyEnabled = false;
                await RestoreOpenCodeConfigAsync();
                SaveOpenCodeNodeStore();
                StatusMessage = $"{node.Name} 已停用；当前没有接入节点，{DisplayPath(OpenCodeConfigPath)} 已尝试恢复。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"恢复 OpenCode 配置失败：{ex.Message}";
            }

            RaisePageSummaryProperties();
        }
    }

    private void NodeDefaultModel_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents || sender is not ComboBox { DataContext: OpenCodeNodeCardModel node, SelectedItem: string model })
        {
            return;
        }

        node.DefaultModel = model;
        RefreshSelectedSections();
        SaveOpenCodeNodeStore();
        StatusMessage = $"{node.Name} 默认模型已切换为 {model}。";
    }

    private async void NodeActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OpenCodeNodeCardModel node, Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "proxy-only":
                CopyToClipboard(BuildProxyOnlyRuntimeCommandText(node));
                node.ProxyOnlyLive = true;
                SelectNode(node);
                SaveOpenCodeNodeStore();
                StatusMessage = $"{node.Name} 的仅代理启动命令已准备并已复制；请在本机终端运行后使用 {node.ProxyEndpoint}，不会改写 opencode.json。";
                break;
            case "latency":
                await RefreshNodeLatencyAsync(node);
                SelectNode(node);
                SaveOpenCodeNodeStore();
                StatusMessage = $"{node.Name} 延迟检测完成：{node.AvailabilityText}。";
                break;
            case "copy":
                CopyToClipboard(BuildNodeConfigSnippet(node));
                SelectNode(node);
                StatusMessage = $"已复制 {node.Name} 的 OpenCode 独立配置。";
                break;
            case "expand":
                SelectNode(node);
                SaveOpenCodeNodeStore();
                StatusMessage = $"{node.Name} 的配置、统计和模型映射已展开。";
                break;
        }
    }

    private void AddTrackedNode(OpenCodeNodeCardModel node)
    {
        allNodes.Add(node);
        node.PropertyChanged += Node_PropertyChanged;
    }

    private void Node_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is OpenCodeNodeCardModel node && selectedNode == node)
        {
            RefreshSelectedSections();
        }

        if (e.PropertyName is nameof(OpenCodeNodeCardModel.IsChosen)
            or nameof(OpenCodeNodeCardModel.ProxyOnlyLive)
            or nameof(OpenCodeNodeCardModel.RequestText)
            or nameof(OpenCodeNodeCardModel.SuccessRateText)
            or nameof(OpenCodeNodeCardModel.TokensText)
            or nameof(OpenCodeNodeCardModel.CostText)
            or nameof(OpenCodeNodeCardModel.AvailabilityText))
        {
            RaisePageSummaryProperties();
        }
    }

    private void ApplyFilters(string? message = null)
    {
        var filtered = allNodes
            .Where(MatchesSearch)
            .ToList();

        ReplaceCollection(VisibleNodes, filtered);
        RefreshGlobalNodeChoices();
        RebuildOverviewStats();
        RefreshSelectedSections();
        RaisePageSummaryProperties();

        StatusMessage = message ?? (filtered.Count == 0
            ? "没有匹配的 OpenCode 节点；可以缩短搜索词或清空搜索。"
            : $"当前显示 {filtered.Count} 个 OpenCode 节点。");
    }

    private bool MatchesSearch(OpenCodeNodeCardModel node)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return node.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.BaseUrl.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.ProtocolBadge.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.ManagedProviderId.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.DefaultModel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.ModelMappings.Any(mapping =>
                mapping.OpenCodeModel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                || mapping.UpstreamModel.Contains(searchText, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshGlobalNodeChoices()
    {
        var previousId = SelectedGlobalNode?.Id;
        var choices = allNodes
            .Where(node => node.ProtocolOption == SelectedProtocol)
            .ToList();

        ReplaceCollection(GlobalNodeChoices, choices);

        var next = choices.FirstOrDefault(node => node.Id == previousId)
            ?? choices.FirstOrDefault(node => node.IsChosen)
            ?? choices.FirstOrDefault();

        if (next is not null)
        {
            selectedGlobalNode = next;
            OnPropertyChanged(nameof(SelectedGlobalNode));
        }
    }

    private void ActivateNode(OpenCodeNodeCardModel node)
    {
        suppressUiEvents = true;
        foreach (var item in allNodes)
        {
            item.IsChosen = item == node;
            if (item != node)
            {
                item.ProxyOnlyLive = false;
            }
        }

        suppressUiEvents = false;
        SelectNode(node);
        RaisePageSummaryProperties();
    }

    private void SelectNode(OpenCodeNodeCardModel node)
    {
        foreach (var item in allNodes)
        {
            item.IsExpanded = item == node;
        }

        selectedNode = node;
        RefreshSelectedSections();
        OnPropertyChanged(nameof(SelectedNodeSubtitle));
        OnPropertyChanged(nameof(RecentRequestSummary));

        if (!suppressUiEvents)
        {
            SaveOpenCodeNodeStore();
        }
    }

    private async Task RefreshNodeLatencyAsync(OpenCodeNodeCardModel node)
    {
        var result = await ProbeNodeLatencyAsync(node.BaseUrl);
        if (result.Succeeded)
        {
            node.SetLatency(true, result.LatencyMs, result.Detail);
        }
        else
        {
            node.SetLatency(false, result.LatencyMs, result.Detail);
        }

        node.MarkLatencyChecked(result.Succeeded);
        RefreshSelectedSections();
        RebuildOverviewStats();
    }

    private static async Task<OpenCodeLatencyProbeResult> ProbeNodeLatencyAsync(string baseUrl)
    {
        if (!TryCreateProbeUri(baseUrl, out var probeUri))
        {
            return new OpenCodeLatencyProbeResult(false, 0, "Base URL 无效");
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, probeUri);
            using var response = await LatencyHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            stopwatch.Stop();

            var latency = Math.Max(1, (int)Math.Round(stopwatch.Elapsed.TotalMilliseconds));
            return new OpenCodeLatencyProbeResult(true, latency, $"HTTP {(int)response.StatusCode} · {latency}ms");
        }
        catch (TaskCanceledException)
        {
            stopwatch.Stop();
            return new OpenCodeLatencyProbeResult(false, 0, "HTTP 探测超时");
        }
        catch (HttpRequestException ex)
        {
            stopwatch.Stop();
            return new OpenCodeLatencyProbeResult(false, 0, $"HTTP 探测失败：{TrimProbeFailure(ex.Message)}");
        }
        catch (InvalidOperationException ex)
        {
            stopwatch.Stop();
            return new OpenCodeLatencyProbeResult(false, 0, $"HTTP 探测失败：{TrimProbeFailure(ex.Message)}");
        }
    }

    private static bool TryCreateProbeUri(string baseUrl, out Uri probeUri)
    {
        probeUri = null!;
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        probeUri = uri;
        return true;
    }

    private static string TrimProbeFailure(string message)
    {
        var trimmed = string.IsNullOrWhiteSpace(message) ? "未知错误" : message.Trim();
        return trimmed.Length <= 64 ? trimmed : $"{trimmed[..64]}...";
    }

    private void RebuildOverviewStats()
    {
        var totalRequests = allNodes.Sum(node => node.Requests);
        var successful = allNodes.Sum(node => node.SuccessfulRequests);
        var failed = allNodes.Sum(node => node.FailedRequests);
        var totalTokens = allNodes.Sum(node => node.TotalTokens);
        var totalCost = allNodes.Sum(node => node.Cost);
        var successRate = totalRequests == 0
            ? "—"
            : $"{(double)successful / Math.Max(1, successful + failed) * 100:0.0}%";

        var stats = new[]
        {
            OpenCodeOverviewStat.Create("节点数", allNodes.Count.ToString(), $"{VisibleNodes.Count} 个可见", "\uE774", OpenCodeBrushes.Brand),
            OpenCodeOverviewStat.Create("激活", allNodes.Any(node => node.IsChosen) ? "1" : "0", GlobalProxyEnabled ? "全局代理" : "独立节点", "\uE73E", OpenCodeBrushes.Green),
            OpenCodeOverviewStat.Create("总请求", FormatCompact(totalRequests), "opencode.db + 代理日志", "\uE8A7", OpenCodeBrushes.Orange),
            OpenCodeOverviewStat.Create("成功率", successRate, $"{failed:N0} 次失败", "\uE9D9", OpenCodeBrushes.Purple),
            OpenCodeOverviewStat.Create("令牌", FormatCompact(totalTokens), "输入/输出/缓存", "\uE950", OpenCodeBrushes.Blue),
            OpenCodeOverviewStat.Create("费用", FormatCurrency(totalCost), "按节点定价估算", "\uE8C7", OpenCodeBrushes.Red)
        };

        ReplaceCollection(OverviewStats, stats);
    }

    private void RefreshSelectedSections()
    {
        var node = selectedNode ?? allNodes.FirstOrDefault();
        if (node is null)
        {
            SelectedNodeStats.Clear();
            SelectedModelMappings.Clear();
            RecentRequests.Clear();
            return;
        }

        var detailStats = new[]
        {
            OpenCodeDetailStat.Create("总请求", node.RequestText, "\uE8A7", OpenCodeBrushes.Blue),
            OpenCodeDetailStat.Create("成功", node.SuccessfulRequests.ToString("N0"), "\uE73E", OpenCodeBrushes.Green),
            OpenCodeDetailStat.Create("失败", node.FailedRequests.ToString("N0"), "\uEA39", OpenCodeBrushes.Red),
            OpenCodeDetailStat.Create("平均延迟", node.AverageLatencyText, "\uE916", OpenCodeBrushes.Orange),
            OpenCodeDetailStat.Create("输入令牌", FormatCompact(node.InputTokens), "\uE74A", OpenCodeBrushes.Purple),
            OpenCodeDetailStat.Create("输出令牌", FormatCompact(node.OutputTokens), "\uE74B", OpenCodeBrushes.Brand),
            OpenCodeDetailStat.Create("缓存读取", FormatCompact(node.CacheReadTokens), "\uE8E5", OpenCodeBrushes.Green),
            OpenCodeDetailStat.Create("费用", node.CostText, "\uE8C7", OpenCodeBrushes.Red)
        };

        ReplaceCollection(SelectedNodeStats, detailStats);
        ReplaceCollection(SelectedModelMappings, node.ModelMappings);
        ReplaceCollection(RecentRequests, node.RecentRequests);
        OnPropertyChanged(nameof(SelectedNodeSubtitle));
        OnPropertyChanged(nameof(RecentRequestSummary));
    }

    private void RaiseGlobalProxyProperties()
    {
        OnPropertyChanged(nameof(GlobalProxySummary));
        OnPropertyChanged(nameof(GlobalProxyConfigLine));
    }

    private void RaisePageSummaryProperties()
    {
        OnPropertyChanged(nameof(ChosenNodeText));
        OnPropertyChanged(nameof(NodeListTitle));
        OnPropertyChanged(nameof(EmptyNodesVisibility));
        OnPropertyChanged(nameof(GlobalProxySummary));
        OnPropertyChanged(nameof(GlobalProxyConfigLine));
        OnPropertyChanged(nameof(SelectedNodeSubtitle));
        OnPropertyChanged(nameof(RecentRequestSummary));
    }

    private string BuildGlobalProxyConfigSnippet(OpenCodeNodeCardModel node)
    {
        var apiKey = ResolveOpenCodeClientApiKey();
        return string.Join(Environment.NewLine, new[]
        {
            "{",
            "  \"provider\": {",
            "    \"aiusage-opencode-global\": {",
            $"      \"npm\": \"{node.ProviderPackage}\",",
            "      \"options\": {",
            $"        \"baseURL\": \"http://{GlobalBindHost}:{GlobalProxyPort:0}/v1\",",
            $"        \"apiKey\": \"{EscapeJson(apiKey)}\"",
            "      }",
            "    }",
            "  },",
            $"  \"model\": \"aiusage-opencode-global/{EscapeJson(GlobalVirtualModel)}\"",
            "}"
        });
    }

    private string BuildNodeConfigSnippet(OpenCodeNodeCardModel node)
    {
        var apiKey = ResolveOpenCodeClientApiKey();
        return string.Join(Environment.NewLine, new[]
        {
            "{",
            "  \"provider\": {",
            $"    \"{EscapeJson(node.ManagedProviderId)}\": {{",
            $"      \"npm\": \"{node.ProviderPackage}\",",
            "      \"options\": {",
            $"        \"baseURL\": \"{EscapeJson(node.BaseUrl)}\",",
            $"        \"apiKey\": \"{EscapeJson(apiKey)}\"",
            "      }",
            "    }",
            "  },",
            $"  \"model\": \"{EscapeJson(node.ManagedProviderId)}/{EscapeJson(node.DefaultModel)}\"",
            "}"
        });
    }

    private string BuildProxyOnlyRuntimeCommandText(OpenCodeNodeCardModel node)
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.OpenCode,
            node.ProxyPort,
            node.BaseUrl,
            false,
            "127.0.0.1");

        var builder = new StringBuilder();
        builder.AppendLine("# OpenCode 仅代理启动命令：已准备，复制到本机 PowerShell 运行。");
        builder.AppendLine($"# 客户端密钥{OpenCodeClientKeySourceText}；也可改为本机配置的 {OpenCodeClientKeyEnvironmentVariable}。");

        foreach (var pair in command.Environment)
        {
            builder.AppendLine($"$env:{pair.Key} = '{EscapePowerShellSingleQuoted(pair.Value)}'");
        }

        builder.AppendLine($"$env:{OpenCodeClientKeyEnvironmentVariable} = '{EscapePowerShellSingleQuoted(ResolveOpenCodeClientApiKey())}'");
        builder.AppendLine($"& '{EscapePowerShellSingleQuoted(command.FileName)}'");
        return builder.ToString();
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private string ResolveOpenCodeClientApiKey()
    {
        var configured = Environment.GetEnvironmentVariable(OpenCodeClientKeyEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        if (string.IsNullOrWhiteSpace(localClientKey))
        {
            localClientKey = CreateLocalClientKey();
        }

        return localClientKey;
    }

    private string OpenCodeClientKeySourceText
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable(OpenCodeClientKeyEnvironmentVariable);
            return string.IsNullOrWhiteSpace(configured)
                ? "使用本机生成值"
                : $"来自本机环境变量 {OpenCodeClientKeyEnvironmentVariable}";
        }
    }

    private static string CreateLocalClientKey() => $"aiusage-local-{Guid.NewGuid():N}";

    private static string EscapePowerShellSingleQuoted(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private async Task ApplyOpenCodeConfigAsync(OpenCodeNodeCardModel node)
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.OpenCode,
            (int)GlobalProxyPort,
            node.BaseUrl,
            AllowLanBinding,
            GlobalBindHost);

        await ManagedConfigBlock.ApplyWithBackupAsync(
            OpenCodeConfigPath,
            OpenCodeConfigBackupPath,
            "OpenCodeProxy",
            BuildOpenCodeManagedBlock(command, node));

        RaiseGlobalProxyProperties();
    }

    private async Task<bool> RestoreOpenCodeConfigAsync()
    {
        var restored = await ManagedConfigBlock.RestoreFromBackupAsync(OpenCodeConfigPath, OpenCodeConfigBackupPath);
        RaiseGlobalProxyProperties();
        return restored;
    }

    private string BuildOpenCodeManagedBlock(RuntimeCommand command, OpenCodeNodeCardModel node)
    {
        var environment = command.Environment.ToArray();
        var apiKey = ResolveOpenCodeClientApiKey();
        var builder = new StringBuilder();
        builder.AppendLine("{");
        builder.AppendLine("  \"provider\": {");
        builder.AppendLine("    \"aiusage-opencode-global\": {");
        builder.AppendLine($"      \"npm\": \"{EscapeJson(node.ProviderPackage)}\",");
        builder.AppendLine("      \"options\": {");
        builder.AppendLine($"        \"baseURL\": \"http://{GlobalBindHost}:{GlobalProxyPort:0}/v1\",");
        builder.AppendLine($"        \"apiKey\": \"{EscapeJson(apiKey)}\"");
        builder.AppendLine("      }");
        builder.AppendLine("    }");
        builder.AppendLine("  },");
        builder.AppendLine($"  \"model\": \"aiusage-opencode-global/{EscapeJson(GlobalVirtualModel)}\",");
        builder.AppendLine("  \"aiusage\": {");
        builder.AppendLine($"    \"node\": \"{EscapeJson(node.Name)}\",");
        builder.AppendLine($"    \"upstreamBaseURL\": \"{EscapeJson(node.BaseUrl)}\",");
        builder.AppendLine($"    \"defaultModel\": \"{EscapeJson(node.DefaultModel)}\",");
        builder.AppendLine($"    \"executable\": \"{EscapeJson(command.FileName)}\",");
        builder.AppendLine("    \"environment\": {");
        for (var index = 0; index < environment.Length; index++)
        {
            var pair = environment[index];
            var suffix = index + 1 == environment.Length ? string.Empty : ",";
            builder.AppendLine($"      \"{EscapeJson(pair.Key)}\": \"{EscapeJson(pair.Value)}\"{suffix}");
        }

        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string DisplayPath(string path) =>
        path.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~", StringComparison.OrdinalIgnoreCase);

    private string LoadOpenCodeNodeStore()
    {
        if (!File.Exists(OpenCodeNodeStorePath))
        {
            LoadTemplateNodes();
            return "本机未发现节点配置，已提供模板；新增节点、切换节点或应用配置后会保存到本机 JSON。";
        }

        try
        {
            var json = File.ReadAllText(OpenCodeNodeStorePath, Encoding.UTF8);
            var store = JsonSerializer.Deserialize<OpenCodeNodeStoreDocument>(json, NodeStoreJsonOptions);
            if (store?.Nodes is null || store.Nodes.Count == 0)
            {
                LoadTemplateNodes();
                return "本机节点配置为空，已提供模板；保存后会写回本机 JSON。";
            }

            globalProxyEnabled = store.GlobalProxyEnabled;
            allowLanBinding = store.AllowLanBinding;
            globalProxyPort = NormalizeGlobalPort(store.GlobalProxyPort, 14401);
            globalVirtualModel = string.IsNullOrWhiteSpace(store.GlobalVirtualModel)
                ? "opencode/global-auto"
                : store.GlobalVirtualModel.Trim();
            localClientKey = string.IsNullOrWhiteSpace(store.LocalClientKey)
                ? CreateLocalClientKey()
                : store.LocalClientKey.Trim();
            selectedProtocol = NormalizeProtocolOption(store.SelectedProtocol);
            loadedSelectedNodeId = store.SelectedNodeId;
            loadedSelectedGlobalNodeId = store.SelectedGlobalNodeId;

            foreach (var item in store.Nodes)
            {
                if (CreateNodeFromStore(item) is { } node)
                {
                    AddTrackedNode(node);
                }
            }

            if (allNodes.Count == 0)
            {
                LoadTemplateNodes();
                return "本机节点配置未包含可用节点，已提供模板。";
            }

            customNodeSerial = Math.Max(Math.Max(1, store.CustomNodeSerial), NextCustomNodeSerial(allNodes));
            return $"已从本机节点配置载入 {allNodes.Count} 个 OpenCode 节点：{DisplayPath(OpenCodeNodeStorePath)}。";
        }
        catch (Exception ex)
        {
            LoadTemplateNodes();
            return $"读取本机节点配置失败，已提供模板：{ex.Message}";
        }
    }

    private void LoadTemplateNodes()
    {
        foreach (var node in CreateTemplateNodes())
        {
            AddTrackedNode(node);
        }

        globalProxyEnabled = false;
        selectedProtocol = OpenAICompatibleProtocol;
        customNodeSerial = 1;
    }

    private void SaveOpenCodeNodeStore()
    {
        try
        {
            Directory.CreateDirectory(settingsDirectory);
            var store = new OpenCodeNodeStoreDocument
            {
                Version = 1,
                GlobalProxyEnabled = GlobalProxyEnabled,
                AllowLanBinding = AllowLanBinding,
                GlobalProxyPort = GlobalProxyPort,
                GlobalVirtualModel = GlobalVirtualModel,
                LocalClientKey = localClientKey,
                SelectedProtocol = SelectedProtocol,
                SelectedNodeId = selectedNode?.Id,
                SelectedGlobalNodeId = SelectedGlobalNode?.Id,
                CustomNodeSerial = customNodeSerial,
                Nodes = allNodes.Select(CreateStoreItem).ToList()
            };

            var json = JsonSerializer.Serialize(store, NodeStoreJsonOptions)
                .ReplaceLineEndings(Environment.NewLine);
            File.WriteAllText(OpenCodeNodeStorePath, json, Encoding.UTF8);
            ConfigSyncText = $"节点配置已保存到 {DisplayPath(OpenCodeNodeStorePath)}；应用配置仍会写入 {DisplayPath(OpenCodeConfigPath)}。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存 OpenCode 节点配置失败：{ex.Message}";
        }
    }

    private static OpenCodeNodeStoreItem CreateStoreItem(OpenCodeNodeCardModel node)
    {
        return new OpenCodeNodeStoreItem
        {
            Id = node.Id,
            Name = node.Name,
            BaseUrl = node.BaseUrl,
            ProtocolOption = node.ProtocolOption,
            ProtocolBadge = node.ProtocolBadge,
            Description = node.Description,
            ManagedProviderId = node.ManagedProviderId,
            ProxyPort = node.ProxyPort,
            Accent = AccentNameForBrush(node.AccentBrush),
            Models = node.Models.ToList(),
            DefaultModel = node.DefaultModel,
            IsChosen = node.IsChosen,
            ProxyOnlyLive = node.ProxyOnlyLive,
            Requests = node.Requests,
            SuccessfulRequests = node.SuccessfulRequests,
            FailedRequests = node.FailedRequests,
            InputTokens = node.InputTokens,
            OutputTokens = node.OutputTokens,
            CacheReadTokens = node.CacheReadTokens,
            CacheCreateTokens = node.CacheCreateTokens,
            Cost = node.Cost,
            LastSyncText = node.LastSyncText
        };
    }

    private static OpenCodeNodeCardModel? CreateNodeFromStore(OpenCodeNodeStoreItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Id)
            || string.IsNullOrWhiteSpace(item.Name)
            || string.IsNullOrWhiteSpace(item.BaseUrl)
            || string.IsNullOrWhiteSpace(item.ManagedProviderId))
        {
            return null;
        }

        var protocol = NormalizeProtocolOption(item.ProtocolOption);
        var models = item.Models
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var defaultModel = string.IsNullOrWhiteSpace(item.DefaultModel)
            ? models.FirstOrDefault() ?? "gpt-4.1-mini"
            : item.DefaultModel.Trim();
        if (!models.Contains(defaultModel, StringComparer.OrdinalIgnoreCase))
        {
            models.Insert(0, defaultModel);
        }

        var node = OpenCodeNodeCardModel.Create(
            item.Id.Trim(),
            item.Name.Trim(),
            item.BaseUrl.Trim(),
            protocol,
            string.IsNullOrWhiteSpace(item.ProtocolBadge) ? ProtocolBadgeFor(protocol) : item.ProtocolBadge.Trim(),
            string.IsNullOrWhiteSpace(item.Description) ? "从本机 JSON 读取的 OpenCode 节点。" : item.Description.Trim(),
            item.ManagedProviderId.Trim(),
            NormalizePort(item.ProxyPort, 14401),
            BrushForAccent(item.Accent),
            models,
            Math.Max(0, item.Requests),
            Math.Max(0, item.SuccessfulRequests),
            Math.Max(0, item.FailedRequests),
            Math.Max(0, item.InputTokens),
            Math.Max(0, item.OutputTokens),
            Math.Max(0, item.CacheReadTokens),
            Math.Max(0, item.CacheCreateTokens),
            Math.Max(0, item.Cost),
            string.IsNullOrWhiteSpace(item.LastSyncText) ? "本机 JSON" : item.LastSyncText.Trim());

        node.DefaultModel = defaultModel;
        node.IsChosen = item.IsChosen;
        node.ProxyOnlyLive = item.ProxyOnlyLive;
        return node;
    }

    private static IReadOnlyList<OpenCodeNodeCardModel> CreateTemplateNodes()
    {
        return new List<OpenCodeNodeCardModel>
        {
            OpenCodeNodeCardModel.Create(
                "opencode-template-openai",
                "OpenAI 兼容模板",
                "https://api.openai.com/v1",
                OpenAICompatibleProtocol,
                "OpenAI 聊天 · 配置模板",
                "本机配置模板：填入 API Key 后可作为 OpenCode 上游。",
                "aiusage-opencode-openai",
                14401,
                OpenCodeBrushes.Brand,
                new[] { "gpt-4.1-mini", "gpt-4.1", "o4-mini" },
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                "模板 · 未保存"),
            OpenCodeNodeCardModel.Create(
                "opencode-template-anthropic",
                "Anthropic 模板",
                "https://api.anthropic.com",
                AnthropicProtocol,
                "Anthropic · 配置模板",
                "本机配置模板：用于保留 Anthropic wire 格式的上游。",
                "aiusage-opencode-anthropic",
                14405,
                OpenCodeBrushes.Orange,
                new[] { "claude-sonnet-4", "claude-opus-4", "claude-haiku-3.5" },
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                "模板 · 未保存"),
            OpenCodeNodeCardModel.Create(
                "opencode-template-responses",
                "Responses 模板",
                "https://api.openai.com/v1",
                ResponsesProtocol,
                "Responses · 配置模板",
                "本机配置模板：用于 Responses API 形态的 OpenCode 节点。",
                "aiusage-opencode-responses",
                14407,
                OpenCodeBrushes.Purple,
                new[] { "gpt-4.1-mini", "gpt-4o-mini" },
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                "模板 · 未保存"),
            OpenCodeNodeCardModel.Create(
                "opencode-template-local",
                "本机 Ollama 模板",
                "http://127.0.0.1:11434/v1",
                OpenAICompatibleProtocol,
                "OpenAI 聊天 · 本机入口",
                "本机配置模板：适合连接本机 OpenAI 兼容服务。",
                "aiusage-opencode-local",
                14411,
                OpenCodeBrushes.Green,
                new[] { "qwen2.5-coder:32b", "llama-3.3", "deepseek-coder" },
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                "模板 · 未保存")
        };
    }

    private static string NormalizeProtocolOption(string? protocol)
    {
        return protocol switch
        {
            AnthropicProtocol => AnthropicProtocol,
            ResponsesProtocol => ResponsesProtocol,
            OpenAICompatibleProtocol => OpenAICompatibleProtocol,
            "OpenAI Compatible" => OpenAICompatibleProtocol,
            _ => OpenAICompatibleProtocol
        };
    }

    private static string ProtocolBadgeFor(string protocol)
    {
        return protocol switch
        {
            AnthropicProtocol => "Anthropic · 本机入口",
            ResponsesProtocol => "Responses · 本机代理",
            _ => "OpenAI 聊天 · 本机入口"
        };
    }

    private static int NormalizePort(int port, int fallback) =>
        port >= 1024 && port <= 65535 ? port : fallback;

    private static double NormalizeGlobalPort(double port, double fallback) =>
        double.IsNaN(port) ? fallback : Math.Clamp(Math.Round(port), 1024, 65535);

    private static int NextCustomNodeSerial(IEnumerable<OpenCodeNodeCardModel> nodes)
    {
        var next = 1;
        foreach (var node in nodes)
        {
            const string prefix = "custom-opencode-";
            if (node.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(node.Id[prefix.Length..], out var serial))
            {
                next = Math.Max(next, serial + 1);
            }
        }

        return next;
    }

    private static string AccentNameForBrush(SolidColorBrush brush)
    {
        var color = brush.Color;
        if (color == OpenCodeBrushes.Blue.Color)
        {
            return "blue";
        }

        if (color == OpenCodeBrushes.Green.Color)
        {
            return "green";
        }

        if (color == OpenCodeBrushes.Orange.Color)
        {
            return "orange";
        }

        if (color == OpenCodeBrushes.Purple.Color)
        {
            return "purple";
        }

        if (color == OpenCodeBrushes.Red.Color)
        {
            return "red";
        }

        return "brand";
    }

    private static SolidColorBrush BrushForAccent(string? accent)
    {
        return accent?.Trim().ToLowerInvariant() switch
        {
            "blue" => OpenCodeBrushes.Blue,
            "green" => OpenCodeBrushes.Green,
            "orange" => OpenCodeBrushes.Orange,
            "purple" => OpenCodeBrushes.Purple,
            "red" => OpenCodeBrushes.Red,
            _ => OpenCodeBrushes.Brand
        };
    }

    private readonly record struct OpenCodeLatencyProbeResult(bool Succeeded, int LatencyMs, string Detail);

    private sealed class OpenCodeNodeStoreDocument
    {
        public int Version { get; set; } = 1;
        public bool GlobalProxyEnabled { get; set; }
        public bool AllowLanBinding { get; set; }
        public double GlobalProxyPort { get; set; } = 14401;
        public string GlobalVirtualModel { get; set; } = "opencode/global-auto";
        public string LocalClientKey { get; set; } = string.Empty;
        public string SelectedProtocol { get; set; } = OpenAICompatibleProtocol;
        public string? SelectedNodeId { get; set; }
        public string? SelectedGlobalNodeId { get; set; }
        public int CustomNodeSerial { get; set; } = 1;
        public List<OpenCodeNodeStoreItem> Nodes { get; set; } = new();
    }

    private sealed class OpenCodeNodeStoreItem
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string BaseUrl { get; set; } = string.Empty;
        public string ProtocolOption { get; set; } = OpenAICompatibleProtocol;
        public string ProtocolBadge { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ManagedProviderId { get; set; } = string.Empty;
        public int ProxyPort { get; set; } = 14401;
        public string Accent { get; set; } = "brand";
        public List<string> Models { get; set; } = new();
        public string DefaultModel { get; set; } = string.Empty;
        public bool IsChosen { get; set; }
        public bool ProxyOnlyLive { get; set; }
        public int Requests { get; set; }
        public int SuccessfulRequests { get; set; }
        public int FailedRequests { get; set; }
        public int InputTokens { get; set; }
        public int OutputTokens { get; set; }
        public int CacheReadTokens { get; set; }
        public int CacheCreateTokens { get; set; }
        public double Cost { get; set; }
        public string LastSyncText { get; set; } = string.Empty;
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

    private static string FormatCurrency(double value) => value <= 0 ? "$0.00" : $"${value:0.00}";

    private static string FormatCompact(int value)
    {
        var absolute = Math.Abs(value);
        return absolute switch
        {
            >= 1_000_000 => $"{value / 1_000_000d:0.#}M",
            >= 1_000 => $"{value / 1_000d:0.#}K",
            _ => value.ToString("N0")
        };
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

public sealed class OpenCodeNodeCardModel : OpenCodeNotifyModel
{
    private bool isChosen;
    private bool isExpanded;
    private bool proxyOnlyLive;
    private string defaultModel;
    private bool availabilitySucceeded;
    private int latencyMs;
    private string availabilityDetail = "未测试";
    private int requests;
    private int successfulRequests;
    private int failedRequests;
    private int inputTokens;
    private int outputTokens;
    private int cacheReadTokens;
    private double cost;
    private string lastSyncText;

    private OpenCodeNodeCardModel(
        string id,
        string name,
        string baseUrl,
        string protocolOption,
        string protocolBadge,
        string description,
        string managedProviderId,
        int proxyPort,
        SolidColorBrush accentBrush,
        IReadOnlyList<string> models,
        int requests,
        int successfulRequests,
        int failedRequests,
        int inputTokens,
        int outputTokens,
        int cacheReadTokens,
        int cacheCreateTokens,
        double cost,
        string lastSyncText)
    {
        Id = id;
        Name = name;
        BaseUrl = baseUrl;
        ProtocolOption = protocolOption;
        ProtocolBadge = protocolBadge;
        Description = description;
        ManagedProviderId = managedProviderId;
        ProxyPort = proxyPort;
        AccentBrush = accentBrush;
        AccentSoftBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.13);
        BadgeBackgroundBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.12);
        BadgeBorderBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.28);
        Models = new ObservableCollection<string>(models);
        defaultModel = Models.FirstOrDefault() ?? "gpt-4.1-mini";
        this.requests = requests;
        this.successfulRequests = successfulRequests;
        this.failedRequests = failedRequests;
        this.inputTokens = inputTokens;
        this.outputTokens = outputTokens;
        this.cacheReadTokens = cacheReadTokens;
        CacheCreateTokens = cacheCreateTokens;
        this.cost = cost;
        this.lastSyncText = lastSyncText;
        ProviderPackage = protocolOption switch
        {
            "Anthropic" => "@ai-sdk/anthropic",
            "Responses" => "@ai-sdk/openai-responses",
            _ => "@ai-sdk/openai-compatible"
        };

        RebuildModelMappings();
    }

    public string Id { get; }
    public string Name { get; }
    public string BaseUrl { get; }
    public string ProtocolOption { get; }
    public string ProtocolBadge { get; }
    public string Description { get; }
    public string ManagedProviderId { get; }
    public int ProxyPort { get; }
    public string ProviderPackage { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush BadgeBackgroundBrush { get; }
    public SolidColorBrush BadgeBorderBrush { get; }
    public ObservableCollection<string> Models { get; }
    public ObservableCollection<OpenCodeModelMappingItem> ModelMappings { get; } = new();
    public ObservableCollection<OpenCodeRecentRequestItem> RecentRequests { get; } = new();

    public static OpenCodeNodeCardModel Create(
        string id,
        string name,
        string baseUrl,
        string protocolOption,
        string protocolBadge,
        string description,
        string managedProviderId,
        int proxyPort,
        SolidColorBrush accentBrush,
        IReadOnlyList<string> models,
        int requests,
        int successfulRequests,
        int failedRequests,
        int inputTokens,
        int outputTokens,
        int cacheReadTokens,
        int cacheCreateTokens,
        double cost,
        string lastSyncText)
    {
        return new OpenCodeNodeCardModel(
            id,
            name,
            baseUrl,
            protocolOption,
            protocolBadge,
            description,
            managedProviderId,
            proxyPort,
            accentBrush,
            models,
            requests,
            successfulRequests,
            failedRequests,
            inputTokens,
            outputTokens,
            cacheReadTokens,
            cacheCreateTokens,
            cost,
            lastSyncText);
    }

    public bool IsChosen
    {
        get => isChosen;
        set
        {
            if (SetProperty(ref isChosen, value))
            {
                RaiseStateBrushes();
            }
        }
    }

    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (SetProperty(ref isExpanded, value))
            {
                OnPropertyChanged(nameof(DetailVisibility));
                OnPropertyChanged(nameof(ExpandGlyph));
            }
        }
    }

    public bool ProxyOnlyLive
    {
        get => proxyOnlyLive;
        set
        {
            if (SetProperty(ref proxyOnlyLive, value))
            {
                RaiseStateBrushes();
                OnPropertyChanged(nameof(ProxyOnlyBrush));
                OnPropertyChanged(nameof(ProxyOnlyToolTip));
            }
        }
    }

    public string DefaultModel
    {
        get => defaultModel;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && SetProperty(ref defaultModel, value))
            {
                RebuildModelMappings();
                OnPropertyChanged(nameof(ManagedConfigLine));
            }
        }
    }

    public int Requests => requests;
    public int SuccessfulRequests => successfulRequests;
    public int FailedRequests => failedRequests;
    public int InputTokens => inputTokens;
    public int OutputTokens => outputTokens;
    public int CacheReadTokens => cacheReadTokens;
    public int CacheCreateTokens { get; private set; }
    public int TotalTokens => inputTokens + outputTokens + cacheReadTokens + CacheCreateTokens;
    public double Cost => cost;
    public string LastSyncText => lastSyncText;
    public string RequestText => requests.ToString("N0");
    public string TokensText => FormatCompact(TotalTokens);
    public string CostText => FormatCurrency(cost);
    public string SuccessRateText => requests == 0 ? "—" : $"{(double)successfulRequests / Math.Max(1, successfulRequests + failedRequests) * 100:0.0}%";
    public string AverageLatencyText => latencyMs > 0 ? $"{latencyMs}ms" : "—";
    public string ProxyEndpoint => $"http://127.0.0.1:{ProxyPort}/v1";
    public string ManagedConfigLine => $"provider={ManagedProviderId}, model={DefaultModel}, mode={(ProtocolBadge.Contains("代理", StringComparison.OrdinalIgnoreCase) ? "代理" : "本机入口")}";
    public Visibility DetailVisibility => IsExpanded ? Visibility.Visible : Visibility.Collapsed;
    public string ExpandGlyph => IsExpanded ? "\uE70E" : "\uE70D";
    public string ProtocolGlyph => ProtocolOption switch
    {
        "Anthropic" => "\uE950",
        "Responses" => "\uE8EF",
        _ => "\uE774"
    };

    public string AvailabilityText => latencyMs > 0 || availabilitySucceeded || availabilityDetail != "未测试"
        ? availabilityDetail
        : "未测试";

    public string AvailabilityGlyph => availabilitySucceeded ? "\uE73E" : latencyMs == 0 && availabilityDetail == "未测试" ? "\uE711" : "\uEA39";
    public SolidColorBrush AvailabilityBrush => availabilitySucceeded
        ? OpenCodeBrushes.Green
        : latencyMs == 0 && availabilityDetail == "未测试"
            ? OpenCodeBrushes.Gray
            : OpenCodeBrushes.Red;

    public string ChosenStateText => IsChosen ? "已接入" : ProxyOnlyLive ? "仅代理" : "可切换";
    public SolidColorBrush ChosenBrush => IsChosen ? OpenCodeBrushes.Brand : ProxyOnlyLive ? OpenCodeBrushes.Purple : OpenCodeBrushes.Gray;
    public SolidColorBrush ChosenBackgroundBrush => OpenCodeBrushes.WithOpacity(ChosenBrush, 0.12);
    public SolidColorBrush ChosenBorderBrush => OpenCodeBrushes.WithOpacity(ChosenBrush, 0.28);
    public SolidColorBrush CardBorderBrush => IsChosen || ProxyOnlyLive
        ? OpenCodeBrushes.WithOpacity(ChosenBrush, 0.48)
        : OpenCodeBrushes.WithOpacity(AccentBrush, 0.22);

    public SolidColorBrush ProxyOnlyBrush => ProxyOnlyLive ? OpenCodeBrushes.Purple : OpenCodeBrushes.Gray;
    public string ProxyOnlyToolTip => ProxyOnlyLive ? "停止仅代理运行" : $"仅启动 {ProxyEndpoint}，不改写 opencode.json";

    public void SetLatency(bool succeeded, int latency, string detail)
    {
        availabilitySucceeded = succeeded;
        latencyMs = latency;
        availabilityDetail = detail;
        OnPropertyChanged(nameof(AvailabilityText));
        OnPropertyChanged(nameof(AvailabilityGlyph));
        OnPropertyChanged(nameof(AvailabilityBrush));
        OnPropertyChanged(nameof(AverageLatencyText));
    }

    public void MarkLatencyChecked(bool succeeded)
    {
        lastSyncText = succeeded
            ? $"HTTP 探测 · {DateTime.Now:HH:mm:ss}"
            : $"检测失败 · {DateTime.Now:HH:mm:ss}";
        OnPropertyChanged(nameof(LastSyncText));
    }

    public void MarkCCSwitchSynced()
    {
        lastSyncText = "cc-switch · 刚刚";
        OnPropertyChanged(nameof(LastSyncText));
    }

    private void RebuildModelMappings()
    {
        ModelMappings.Clear();
        foreach (var model in Models)
        {
            var routeModel = model == DefaultModel ? "opencode/default" : $"opencode/{ShortModelName(model)}";
            ModelMappings.Add(new OpenCodeModelMappingItem(
                routeModel,
                model,
                ProtocolBadge,
                PricingTextFor(model),
                model == DefaultModel,
                AccentBrush));
        }
    }

    private void RaiseStateBrushes()
    {
        OnPropertyChanged(nameof(ChosenStateText));
        OnPropertyChanged(nameof(ChosenBrush));
        OnPropertyChanged(nameof(ChosenBackgroundBrush));
        OnPropertyChanged(nameof(ChosenBorderBrush));
        OnPropertyChanged(nameof(CardBorderBrush));
    }

    private void RaiseStatProperties()
    {
        OnPropertyChanged(nameof(Requests));
        OnPropertyChanged(nameof(SuccessfulRequests));
        OnPropertyChanged(nameof(FailedRequests));
        OnPropertyChanged(nameof(InputTokens));
        OnPropertyChanged(nameof(OutputTokens));
        OnPropertyChanged(nameof(CacheReadTokens));
        OnPropertyChanged(nameof(CacheCreateTokens));
        OnPropertyChanged(nameof(TotalTokens));
        OnPropertyChanged(nameof(Cost));
        OnPropertyChanged(nameof(RequestText));
        OnPropertyChanged(nameof(TokensText));
        OnPropertyChanged(nameof(CostText));
        OnPropertyChanged(nameof(SuccessRateText));
    }

    private static string ShortModelName(string model)
    {
        var slash = model.LastIndexOf('/');
        var trimmed = slash >= 0 ? model[(slash + 1)..] : model;
        return trimmed.Replace(':', '-').Replace('.', '-');
    }

    private static string PricingTextFor(string model)
    {
        if (model.Contains("ollama", StringComparison.OrdinalIgnoreCase)
            || model.Contains("qwen", StringComparison.OrdinalIgnoreCase)
            || model.Contains("llama", StringComparison.OrdinalIgnoreCase))
        {
            return "本机模型 · $0";
        }

        if (model.Contains("claude", StringComparison.OrdinalIgnoreCase))
        {
            return "输入 $3/M · 输出 $15/M";
        }

        if (model.Contains("mini", StringComparison.OrdinalIgnoreCase))
        {
            return "输入 $0.15/M · 输出 $0.60/M";
        }

        return "输入 $2/M · 输出 $8/M";
    }

    private static string FormatCurrency(double value) => value <= 0 ? "$0.00" : $"${value:0.00}";

    private static string FormatCompact(int value)
    {
        var absolute = Math.Abs(value);
        return absolute switch
        {
            >= 1_000_000 => $"{value / 1_000_000d:0.#}M",
            >= 1_000 => $"{value / 1_000d:0.#}K",
            _ => value.ToString("N0")
        };
    }
}

public sealed class OpenCodeOverviewStat
{
    public static OpenCodeOverviewStat Create(string label, string value, string detail, string glyph, SolidColorBrush accentBrush)
    {
        return new OpenCodeOverviewStat
        {
            Label = label,
            Value = value,
            Detail = detail,
            Glyph = glyph,
            AccentBrush = accentBrush,
            BackgroundBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.12),
            BorderBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.22)
        };
    }

    public string Label { get; private init; } = string.Empty;
    public string Value { get; private init; } = string.Empty;
    public string Detail { get; private init; } = string.Empty;
    public string Glyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = OpenCodeBrushes.Brand;
    public SolidColorBrush BackgroundBrush { get; private init; } = OpenCodeBrushes.WithOpacity(OpenCodeBrushes.Brand, 0.12);
    public SolidColorBrush BorderBrush { get; private init; } = OpenCodeBrushes.WithOpacity(OpenCodeBrushes.Brand, 0.22);
}

public sealed class OpenCodeDetailStat
{
    public static OpenCodeDetailStat Create(string label, string value, string glyph, SolidColorBrush accentBrush)
    {
        return new OpenCodeDetailStat
        {
            Label = label,
            Value = value,
            Glyph = glyph,
            AccentBrush = accentBrush,
            BackgroundBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.12)
        };
    }

    public string Label { get; private init; } = string.Empty;
    public string Value { get; private init; } = string.Empty;
    public string Glyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = OpenCodeBrushes.Brand;
    public SolidColorBrush BackgroundBrush { get; private init; } = OpenCodeBrushes.WithOpacity(OpenCodeBrushes.Brand, 0.12);
}

public sealed class OpenCodeModelMappingItem : OpenCodeNotifyModel
{
    private bool isDefault;

    public OpenCodeModelMappingItem(
        string openCodeModel,
        string upstreamModel,
        string routeBadge,
        string pricingText,
        bool isDefault,
        SolidColorBrush accentBrush)
    {
        OpenCodeModel = openCodeModel;
        UpstreamModel = upstreamModel;
        RouteBadge = routeBadge;
        PricingText = pricingText;
        this.isDefault = isDefault;
        AccentBrush = accentBrush;
        DefaultBackgroundBrush = OpenCodeBrushes.WithOpacity(accentBrush, 0.12);
    }

    public string OpenCodeModel { get; }
    public string UpstreamModel { get; }
    public string RouteBadge { get; }
    public string PricingText { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush DefaultBackgroundBrush { get; }
    public Visibility DefaultVisibility => isDefault ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class OpenCodeRecentRequestItem
{
    public OpenCodeRecentRequestItem(
        string model,
        string statusText,
        string statusGlyph,
        SolidColorBrush statusBrush,
        string detail,
        string costText,
        string timeText)
    {
        Model = $"{model} · {statusText}";
        StatusGlyph = statusGlyph;
        StatusBrush = statusBrush;
        Detail = detail;
        CostText = costText;
        TimeText = timeText;
    }

    public string Model { get; }
    public string StatusGlyph { get; }
    public SolidColorBrush StatusBrush { get; }
    public string Detail { get; }
    public string CostText { get; }
    public string TimeText { get; }
}

public abstract class OpenCodeNotifyModel : INotifyPropertyChanged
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

public static class OpenCodeBrushes
{
    public static SolidColorBrush Brand { get; } = Create(35, 193, 177);
    public static SolidColorBrush Blue { get; } = Create(52, 120, 246);
    public static SolidColorBrush Green { get; } = Create(31, 166, 89);
    public static SolidColorBrush Orange { get; } = Create(221, 132, 34);
    public static SolidColorBrush Purple { get; } = Create(149, 89, 230);
    public static SolidColorBrush Red { get; } = Create(216, 64, 72);
    public static SolidColorBrush Gray { get; } = Create(112, 118, 128);

    public static SolidColorBrush WithOpacity(SolidColorBrush brush, double opacity)
    {
        var color = brush.Color;
        return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B));
    }

    private static SolidColorBrush Create(byte red, byte green, byte blue, double opacity = 1)
    {
        return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), red, green, blue));
    }
}
