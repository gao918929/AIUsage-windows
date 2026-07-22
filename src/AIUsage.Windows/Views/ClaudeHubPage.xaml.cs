using AIUsage.Core.Models;
using AIUsage.Core.Services;
using System.Diagnostics;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;

namespace AIUsage.Windows.Views;

public sealed partial class ClaudeHubPage : Page, INotifyPropertyChanged
{
    private const string ClaudeNodeStoreFileName = "aiusage-claude-nodes.json";
    private const int ClaudeNodeStoreVersion = 1;
    private const string CodeProduct = "Code";
    private const string DesktopProduct = "Desktop";
    private const string ScienceProduct = "Science";
    private const int ClaudeCodePort = 15740;
    private const int ClaudeSciencePort = 15741;
    private const double DefaultDesktopPort = 15732;
    private const string DefaultDesktopModelMode = "智能路由 · 来自选中节点模型/模板";
    private const string NodeDesktopModelMode = "节点模型 · 选中节点全部模型";
    private const string TestStateUntested = "untested";
    private const string TestStateSucceeded = "succeeded";
    private const string TestStateFailed = "failed";
    private static readonly string[] LegacySharedClientKeyHashes =
    [
        "8227556013D84F67915E53F79D3662D9B367D9486F6C9B182C01FFCDA60E5CEC",
        "3FFBDF7013802A49EC1B1A9F9913DA3BBCFFA1FE2918076E3E4D67FEE681910C",
        "D164CAF62EA961EE16909A517931DF6C1FE346852C5C0251022A7B71A0ACEBBA"
    ];

    private static readonly HttpClient ClaudeProbeHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(6)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private bool suppressUiEvents = true;
    private readonly string settingsDirectory;
    private readonly string runtimeRoot;
    private readonly string claudeRoot;
    private readonly string claudeNodeStorePath;
    private int customNodeSerial = 1;
    private string localClientKey = CreateLocalClientKey();
    private string selectedProduct = DesktopProduct;
    private ClaudeNodeItem? selectedClaudeNode;
    private bool claudeGlobalProxyEnabled;
    private bool desktopAttached;
    private double desktopPort = DefaultDesktopPort;
    private string desktopPortMessage = "当前端口可用，接入 Desktop 后将锁定到本机 HTTPS。";
    private string desktopModelMode = DefaultDesktopModelMode;
    private Process? scienceProcess;
    private bool scienceLive;
    private bool scienceAutoOpenBrowser = true;
    private string statusMessage = "正在读取本机 Claude 节点配置。";

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ClaudeNodeItem> ClaudeNodes { get; } = new();
    public ObservableCollection<DesktopModelItem> DesktopModels { get; } = new();
    public ObservableCollection<string> DesktopModelModes { get; } =
    [
        DefaultDesktopModelMode,
        NodeDesktopModelMode
    ];

    public ClaudeHubPage()
    {
        var appPaths = WindowsAppPaths.Create();
        (settingsDirectory, _, _, _, _, _, runtimeRoot, _, claudeRoot, _, _) = appPaths;
        claudeNodeStorePath = Path.Combine(settingsDirectory, ClaudeNodeStoreFileName);

        InitializeComponent();

        var storeResult = LoadClaudeNodeStore();
        ApplyStoreSettings(storeResult.Store);
        LoadClaudeNodes(storeResult.Store);
        StatusMessage = BuildInitialStatusMessage(storeResult);
        DataContext = this;
        suppressUiEvents = false;
    }

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    private string LocalClientKey
    {
        get
        {
            if (string.IsNullOrWhiteSpace(localClientKey) || IsLegacySharedClientKey(localClientKey))
            {
                localClientKey = CreateLocalClientKey();
            }

            return localClientKey;
        }
    }

    public ClaudeNodeItem SelectedClaudeNode
    {
        get => EnsureSelectedClaudeNode();
        set
        {
            if (value is not null && SetProperty(ref selectedClaudeNode, value))
            {
                OnPropertyChanged(nameof(ChosenClaudeRouteText));
                OnPropertyChanged(nameof(ClaudeGlobalProxyText));
                RefreshDesktopModels();
                if (!suppressUiEvents)
                {
                    TrySaveClaudeNodeStore();
                }
            }
        }
    }

    public bool ClaudeGlobalProxyEnabled
    {
        get => claudeGlobalProxyEnabled;
        set
        {
            if (SetProperty(ref claudeGlobalProxyEnabled, value))
            {
                OnPropertyChanged(nameof(ClaudeGlobalProxyText));
            }
        }
    }

    public double DesktopPort
    {
        get => desktopPort;
        set => SetProperty(ref desktopPort, double.IsNaN(value) ? DefaultDesktopPort : Math.Round(value));
    }

    public string DesktopPortMessage
    {
        get => desktopPortMessage;
        private set => SetProperty(ref desktopPortMessage, value);
    }

    public string DesktopModelMode
    {
        get => desktopModelMode;
        set => SetProperty(ref desktopModelMode, NormalizeDesktopModelMode(value));
    }

    public bool ScienceAutoOpenBrowser
    {
        get => scienceAutoOpenBrowser;
        set => SetProperty(ref scienceAutoOpenBrowser, value);
    }

    public string ClaudeNodeCountText => $"{ClaudeNodes.Count} 个";
    public string ChosenClaudeRouteText => ClaudeNodes.FirstOrDefault(node => node.IsChosen)?.Name ?? "未激活";
    public string ClaudeRequestCountText => ClaudeNodes.Any(node => node.HasLocalUsage)
        ? ClaudeNodes.Where(node => node.HasLocalUsage).Sum(node => node.Requests).ToString("N0")
        : "未记录";
    public string ClaudeCostText => ClaudeNodes.Any(node => node.HasLocalUsage)
        ? FormatCurrency(ClaudeNodes.Where(node => node.HasLocalUsage).Sum(node => node.Cost))
        : "未记录";
    public string ClaudeGlobalProxyText => ClaudeGlobalProxyEnabled
        ? $"127.0.0.1:{ClaudeCodePort} 正在转发到 {SelectedClaudeNode.Name}；Desktop 接入时沿用此共享路由。"
        : "全局代理关闭；节点仍保留在库中，可单独供 Desktop 或临时启动命令使用。";

    public Visibility CodeSectionVisibility => selectedProduct == CodeProduct ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DesktopSectionVisibility => selectedProduct == DesktopProduct ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ScienceSectionVisibility => selectedProduct == ScienceProduct ? Visibility.Visible : Visibility.Collapsed;

    public SolidColorBrush CodeAccentBrush => ClaudeBrushes.Indigo;
    public SolidColorBrush CodeAccentSoftBrush => ClaudeBrushes.WithOpacity(ClaudeBrushes.Indigo, 0.14);
    public SolidColorBrush DesktopAccentBrush => ClaudeBrushes.ClaudeDesktop;
    public SolidColorBrush DesktopAccentSoftBrush => ClaudeBrushes.WithOpacity(ClaudeBrushes.ClaudeDesktop, 0.14);
    public SolidColorBrush ScienceAccentBrush => ClaudeBrushes.Science;
    public SolidColorBrush ScienceAccentSoftBrush => ClaudeBrushes.WithOpacity(ClaudeBrushes.Science, 0.14);

    public SolidColorBrush CodeTabAccentBrush => TabAccent(CodeProduct, ClaudeBrushes.Indigo);
    public SolidColorBrush DesktopTabAccentBrush => TabAccent(DesktopProduct, ClaudeBrushes.ClaudeDesktop);
    public SolidColorBrush ScienceTabAccentBrush => TabAccent(ScienceProduct, ClaudeBrushes.Science);
    public SolidColorBrush CodeTabBackgroundBrush => TabBackground(CodeProduct, ClaudeBrushes.Indigo);
    public SolidColorBrush DesktopTabBackgroundBrush => TabBackground(DesktopProduct, ClaudeBrushes.ClaudeDesktop);
    public SolidColorBrush ScienceTabBackgroundBrush => TabBackground(ScienceProduct, ClaudeBrushes.Science);
    public SolidColorBrush CodeTabIconBackgroundBrush => TabIconBackground(CodeProduct, ClaudeBrushes.Indigo);
    public SolidColorBrush DesktopTabIconBackgroundBrush => TabIconBackground(DesktopProduct, ClaudeBrushes.ClaudeDesktop);
    public SolidColorBrush ScienceTabIconBackgroundBrush => TabIconBackground(ScienceProduct, ClaudeBrushes.Science);
    public SolidColorBrush CodeTabBorderBrush => TabBorder(CodeProduct, ClaudeBrushes.Indigo);
    public SolidColorBrush DesktopTabBorderBrush => TabBorder(DesktopProduct, ClaudeBrushes.ClaudeDesktop);
    public SolidColorBrush ScienceTabBorderBrush => TabBorder(ScienceProduct, ClaudeBrushes.Science);

    public string DesktopStatusText => desktopAttached ? "已接入" : "未接入";
    public string DesktopStatusGlyph => desktopAttached ? "\uE73E" : "\uE711";
    public string DesktopConnectionButtonText => desktopAttached ? "断开并恢复" : "一键接入 Desktop";
    public string DesktopConnectionGlyph => desktopAttached ? "\uE7A7" : "\uE945";
    public SolidColorBrush DesktopStatusBrush => desktopAttached ? ClaudeBrushes.Green : ClaudeBrushes.Gray;
    public SolidColorBrush DesktopStatusBackgroundBrush => ClaudeBrushes.WithOpacity(DesktopStatusBrush, 0.12);
    public SolidColorBrush DesktopHeroBorderBrush => desktopAttached
        ? ClaudeBrushes.WithOpacity(ClaudeBrushes.ClaudeDesktop, 0.48)
        : ClaudeBrushes.WithOpacity(ClaudeBrushes.Gray, 0.24);

    public string ScienceStatusText => scienceLive ? "运行中" : "已停止";
    public string ScienceStatusGlyph => scienceLive ? "\uE768" : "\uE71A";
    public SolidColorBrush ScienceStatusBrush => scienceLive ? ClaudeBrushes.Green : ClaudeBrushes.Gray;
    public SolidColorBrush ScienceStatusBackgroundBrush => ClaudeBrushes.WithOpacity(ScienceStatusBrush, 0.12);
    public SolidColorBrush ScienceHeroBorderBrush => scienceLive
        ? ClaudeBrushes.WithOpacity(ClaudeBrushes.Science, 0.48)
        : ClaudeBrushes.WithOpacity(ClaudeBrushes.Gray, 0.24);
    public string ScienceEndpoint => "http://127.0.0.1:15741/science";
    public string ScienceUsageText => scienceLive ? "运行中 · 未记录用量" : "未记录";

    private ClaudeNodeItem EnsureSelectedClaudeNode()
    {
        selectedClaudeNode ??= ClaudeNodes.FirstOrDefault();
        return selectedClaudeNode
            ?? throw new InvalidOperationException("Claude 节点库为空，无法选择共享路由。");
    }

    private void ProductTabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string product } && product != selectedProduct)
        {
            selectedProduct = product;
            RaiseTabProperties();
            StatusMessage = product switch
            {
                CodeProduct => "已切到 Claude Code：节点库、统计和全局代理路由保持在同一视图。",
                DesktopProduct => "已切到 Claude Desktop：共享路由、模型目录和 HTTPS 端口可直接检查。",
                ScienceProduct => "已切到 Claude Science：独立运行时和浏览器入口已展开。",
                _ => StatusMessage
            };
        }
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        var storeResult = LoadClaudeNodeStore();
        ApplyStoreSettings(storeResult.Store);
        LoadClaudeNodes(storeResult.Store);

        var settingsState = File.Exists(ClaudeSettingsPath)
            ? $"检测到 settings.json：{DisplayPath(ClaudeSettingsPath)}"
            : $"尚未写入 settings.json：{DisplayPath(ClaudeSettingsPath)}";
        StatusMessage = storeResult.Loaded
            ? $"Claude 本机配置已刷新 · {DateTime.Now:HH:mm:ss}；节点数据来自 {DisplayPath(claudeNodeStorePath)}；{settingsState}"
            : $"{BuildInitialStatusMessage(storeResult)}；{settingsState}";
        RaiseClaudeSummaryProperties();
    }

    private void SelectedClaudeNode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents || sender is not ComboBox { SelectedItem: ClaudeNodeItem node })
        {
            return;
        }

        SelectedClaudeNode = node;
        if (ClaudeGlobalProxyEnabled || desktopAttached)
        {
            ActivateClaudeNode(node);
        }
        else
        {
            StatusMessage = $"已选择 {node.Name}；开启全局代理或接入 Desktop 时会使用此节点。";
        }

        TrySaveClaudeNodeStore();
    }

    private async void ClaudeGlobalProxy_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        try
        {
            if (ClaudeGlobalProxyEnabled)
            {
                ActivateClaudeNode(SelectedClaudeNode);
                await ApplyClaudeCodeConfigAsync(SelectedClaudeNode);
            }
            else
            {
                var restoredSettings = await ManagedConfigBlock.RestoreFromBackupAsync(ClaudeSettingsPath, ClaudeSettingsBackupPath);
                StatusMessage = restoredSettings
                    ? $"全局代理已关闭，已恢复 {DisplayPath(ClaudeSettingsPath)}。"
                    : $"全局代理已关闭；未找到 settings.json 备份，节点库和 Desktop 配置保持可用。";
            }

            TrySaveClaudeNodeStore();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Claude 全局代理配置失败：{ex.Message}";
        }
    }

    private void AddClaudeNodeButton_Click(object sender, RoutedEventArgs e)
    {
        var next = customNodeSerial++;
        var node = new ClaudeNodeItem(
            $"custom-claude-{next}",
            $"Claude 本机节点 {next}",
            $"http://127.0.0.1:{ClaudeCodePort + next}/v1",
            "本机回环代理",
            "新节点已加入共享库，可用于 Code、Desktop 或临时启动命令，入口限定在本机回环地址。",
            0,
            0,
            ClaudeBrushes.Blue,
            ["claude-sonnet-template", "claude-haiku-template"],
            "blue",
            hasLocalUsage: false);

        InsertTrackedClaudeNode(0, node);
        SelectedClaudeNode = node;
        TrySaveClaudeNodeStore();
        StatusMessage = $"{node.Name} 已加入 Claude 节点库，并保存到 {DisplayPath(claudeNodeStorePath)}。";
        RaiseClaudeSummaryProperties();
    }

    private void ClaudeNodeChosen_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents || sender is not ToggleSwitch { DataContext: ClaudeNodeItem node } toggle)
        {
            return;
        }

        if (toggle.IsOn)
        {
            ActivateClaudeNode(node);
            StatusMessage = $"{node.Name} 已成为 Claude 共享路由。";
        }
        else if (!ClaudeNodes.Any(item => item.IsChosen))
        {
            StatusMessage = $"{node.Name} 已停用；当前没有活跃 Claude 节点。";
            RaiseClaudeSummaryProperties();
        }

        TrySaveClaudeNodeStore();
    }

    private async void ClaudeNodeActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: ClaudeNodeItem node, Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "copy":
                if (TryCopyToClipboard(BuildClaudeEnvironmentText(node, ClaudeCodePort)))
                {
                    StatusMessage = $"已复制 {node.Name} 的 Claude Code 启动变量，固定入口为 127.0.0.1:{ClaudeCodePort}，使用本机配置密钥。";
                }
                else
                {
                    StatusMessage = $"{node.Name} 的启动变量复制失败，请检查剪贴板权限；本机配置密钥未写入共享固定值。";
                }
                break;
            case "test":
                StatusMessage = $"正在对 {node.Name} 执行真实 HTTP 探测。";
                await ProbeClaudeNodeConnectivityAsync(node);
                TrySaveClaudeNodeStore();
                break;
            case "edit":
                StatusMessage = $"正在编辑 {node.Name}：Base URL、模型库和 Header 会保存在同一节点卡片中。";
                break;
        }
    }

    private async Task ProbeClaudeNodeConnectivityAsync(ClaudeNodeItem node)
    {
        if (!TryCreateHttpProbeUri(node.Endpoint, out var probeUri, out var validationError) || probeUri is null)
        {
            node.MarkConnectivityFailed(validationError);
            StatusMessage = $"{node.Name} 真实 HTTP 探测失败：{validationError}";
            return;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, probeUri);
            request.Headers.TryAddWithoutValidation("User-Agent", "AIUsage Windows ClaudeHub");
            using var response = await ClaudeProbeHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            var statusText = FormatHttpStatus(response);

            if ((int)response.StatusCode >= 500)
            {
                node.MarkConnectivityFailed($"HTTP {statusText}");
                StatusMessage = $"{node.Name} 真实 HTTP 探测失败：上游返回 HTTP {statusText}。";
                return;
            }

            node.MarkConnectivitySucceeded($"HTTP {statusText}");
            StatusMessage = $"{node.Name} 真实 HTTP 探测成功：收到 HTTP {statusText}；这只代表网络可达。";
        }
        catch (TaskCanceledException ex)
        {
            node.MarkConnectivityFailed("请求超时");
            StatusMessage = $"{node.Name} 真实 HTTP 探测失败：请求超时（{ex.Message}）。";
        }
        catch (HttpRequestException ex)
        {
            node.MarkConnectivityFailed(ex.Message);
            StatusMessage = $"{node.Name} 真实 HTTP 探测失败：{ex.Message}";
        }
        catch (InvalidOperationException ex)
        {
            node.MarkConnectivityFailed(ex.Message);
            StatusMessage = $"{node.Name} 真实 HTTP 探测失败：{ex.Message}";
        }
    }

    private async void DesktopConnectionButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            desktopAttached = !desktopAttached;
            if (desktopAttached)
            {
                ActivateClaudeNode(SelectedClaudeNode);
                await ApplyClaudeDesktopProfileAsync(SelectedClaudeNode);
                StatusMessage = $"Claude Desktop 已接入 {SelectedClaudeNode.Name}，HTTPS 端口 {DesktopPort:0}，配置写入 {DisplayPath(ClaudeSettingsPath)}，使用本机配置密钥。";
            }
            else
            {
                var restored = await ManagedConfigBlock.RestoreFromBackupAsync(ClaudeSettingsPath, ClaudeSettingsBackupPath);
                StatusMessage = restored
                    ? $"Claude Desktop 已断开，已恢复 {DisplayPath(ClaudeSettingsPath)}；Claude Code 路由保持当前设置。"
                    : "Claude Desktop 已断开；未找到 settings.json 备份，Claude Code 路由保持当前设置。";
            }

            TrySaveClaudeNodeStore();
            RaiseDesktopProperties();
        }
        catch (Exception ex)
        {
            desktopAttached = !desktopAttached;
            RaiseDesktopProperties();
            StatusMessage = $"Claude Desktop 配置失败：{ex.Message}";
        }
    }

    private async void OpenClaudeDesktopButton_Click(object sender, RoutedEventArgs e)
    {
        StatusMessage = "正在尝试打开 Claude Desktop。";
        var opened = await TryOpenClaudeDesktopAsync();
        StatusMessage = opened
            ? desktopAttached
                ? "Claude Desktop 已通过 claude:// 或 claude.exe 打开；将继续使用 Gateway HTTPS 路由和本机配置密钥。"
                : "Claude Desktop 已通过 claude:// 或 claude.exe 打开；接入前可先确认模型目录和端口。"
            : "未找到 Claude Desktop：claude:// 协议和 claude.exe 均不可用，请先安装 Claude Desktop 或加入 PATH。";
    }

    private void DesktopModelMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        TrySaveClaudeNodeStore();
        StatusMessage = $"Desktop 模型模式已切换为 {DesktopModelMode}；列表来自选中节点模型/模板。";
    }

    private void DesktopModelOneMillion_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents || sender is not ToggleSwitch { DataContext: DesktopModelItem model })
        {
            return;
        }

        StatusMessage = model.SupportsOneMillion
            ? $"{model.DisplayName} 已提供 1M 上下文变体。"
            : $"{model.DisplayName} 已恢复到标准上下文。";
    }

    private void ManageDesktopModelsButton_Click(object sender, RoutedEventArgs e)
    {
        StatusMessage = $"模型管理已聚焦：{DesktopModels.Count} 个 Desktop 可见模型来自选中节点模型/模板 {SelectedClaudeNode.Name}。";
    }

    private void RestoreDesktopPortButton_Click(object sender, RoutedEventArgs e)
    {
        DesktopPort = 15732;
        DesktopPortMessage = "已恢复默认端口 15732；下次接入 Desktop 时生效。";
        StatusMessage = "Desktop HTTPS 端口已恢复默认值。";
    }

    private async void SaveDesktopPortButton_Click(object sender, RoutedEventArgs e)
    {
        if (DesktopPort is < 1024 or > 65535)
        {
            DesktopPortMessage = "端口必须位于 1024 到 65535 之间。";
            StatusMessage = "Desktop HTTPS 端口未保存：数值超出范围。";
            return;
        }

        if (Math.Abs(DesktopPort - 15740) < 0.1)
        {
            DesktopPortMessage = "Desktop HTTPS 不能与 Claude Code HTTP 端口 15740 共用。";
            StatusMessage = "Desktop HTTPS 端口未保存：与 Code 路由冲突。";
            return;
        }

        DesktopPortMessage = $"端口 {DesktopPort:0} 已保存；当前 Desktop 接入状态会继续使用最新配置。";
        if (desktopAttached)
        {
            await ApplyClaudeDesktopProfileAsync(SelectedClaudeNode);
            TrySaveClaudeNodeStore();
            StatusMessage = $"Desktop HTTPS 端口已保存为 {DesktopPort:0}，并重新写入 {DisplayPath(ClaudeSettingsPath)}。";
            return;
        }

        TrySaveClaudeNodeStore();
        StatusMessage = $"Desktop HTTPS 端口已保存为 {DesktopPort:0}。";
    }

    private async void StartScienceButton_Click(object sender, RoutedEventArgs e)
    {
        StatusMessage = "正在检查 Claude Science runtime。";
        var live = await StartScienceRuntimeAsync();
        SetScienceRuntimeLive(live);

        if (!live)
        {
            var copied = TryCopyToClipboard(BuildScienceStartupCommandText());
            StatusMessage = File.Exists(RuntimeExecutablePath)
                ? copied
                    ? "已尝试启动 Claude Science runtime，但未检测到 15741 端口；已复制本机启动命令，状态未标记为运行中。"
                    : "已尝试启动 Claude Science runtime，但未检测到 15741 端口；启动命令复制失败，状态未标记为运行中。"
                : copied
                    ? $"未找到 Claude Science runtime：{DisplayPath(RuntimeExecutablePath)}；已复制本机启动命令，状态未标记为运行中。"
                    : $"未找到 Claude Science runtime：{DisplayPath(RuntimeExecutablePath)}；启动命令复制失败，状态未标记为运行中。";
            return;
        }

        StatusMessage = ScienceAutoOpenBrowser
            ? "Claude Science runtime 已启动并通过端口检测，正在打开浏览器工作台。"
            : "Claude Science runtime 已启动并通过端口检测，状态已标记为运行中。";

        if (ScienceAutoOpenBrowser)
        {
            var opened = await Launcher.LaunchUriAsync(new Uri(ScienceEndpoint));
            StatusMessage = opened
                ? $"Claude Science runtime 已启动并通过端口检测，已打开 {ScienceEndpoint}。"
                : $"Claude Science runtime 已启动并通过端口检测，但浏览器打开失败：{ScienceEndpoint}。";
        }
    }

    private async void StopScienceButton_Click(object sender, RoutedEventArgs e)
    {
        var stoppedTrackedProcess = false;
        if (scienceProcess is { HasExited: false })
        {
            try
            {
                scienceProcess.Kill(entireProcessTree: true);
                await scienceProcess.WaitForExitAsync();
                stoppedTrackedProcess = true;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                StatusMessage = $"Claude Science runtime 停止失败：{ex.Message}";
            }
        }

        var stillReachable = await IsScienceRuntimeReachableAsync();
        SetScienceRuntimeLive(stillReachable);
        StatusMessage = stillReachable
            ? "检测到 15741 端口仍可访问；未停止非本页启动的 Claude Science runtime，状态保持运行中。"
            : stoppedTrackedProcess
                ? "Claude Science runtime 已停止，15741 端口不可访问。"
                : "未检测到运行中的 Claude Science runtime，状态保持已停止。";
    }

    private async void OpenScienceBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        if (!await IsScienceRuntimeReachableAsync())
        {
            SetScienceRuntimeLive(false);
            var copied = TryCopyToClipboard(BuildScienceStartupCommandText());
            StatusMessage = copied
                ? "未检测到运行中的 Claude Science runtime，不会打开浏览器；已复制本机启动命令。"
                : "未检测到运行中的 Claude Science runtime，不会打开浏览器；启动命令复制失败。";
            return;
        }

        SetScienceRuntimeLive(true);
        StatusMessage = $"正在打开 {ScienceEndpoint}。";
        var opened = await Launcher.LaunchUriAsync(new Uri(ScienceEndpoint));
        StatusMessage = opened
            ? $"已在浏览器打开 {ScienceEndpoint}。"
            : $"浏览器打开失败：{ScienceEndpoint}。";
    }

    private void ScienceConfig_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        StatusMessage = ScienceAutoOpenBrowser
            ? "Science 启动后会自动打开浏览器工作台。"
            : "Science 启动后保持后台运行，可手动打开浏览器。";
    }

    private async Task<bool> TryOpenClaudeDesktopAsync()
    {
        try
        {
            if (await Launcher.LaunchUriAsync(new Uri("claude://")))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException)
        {
        }

        return TryStartClaudeDesktopExecutable();
    }

    private static bool TryStartClaudeDesktopExecutable()
    {
        foreach (var candidate in EnumerateClaudeDesktopExecutableCandidates())
        {
            if (File.Exists(candidate) && TryStartShellProcess(candidate))
            {
                return true;
            }
        }

        return TryStartShellProcess("claude.exe");
    }

    private static IEnumerable<string> EnumerateClaudeDesktopExecutableCandidates()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            yield return Path.Combine(localAppData, "AnthropicClaude", "Claude.exe");
            yield return Path.Combine(localAppData, "Programs", "Claude", "Claude.exe");
            yield return Path.Combine(localAppData, "Claude", "Claude.exe");
        }

        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            yield return Path.Combine(programFiles, "Claude", "Claude.exe");
            yield return Path.Combine(programFiles, "AnthropicClaude", "Claude.exe");
        }

        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            yield return Path.Combine(programFilesX86, "Claude", "Claude.exe");
            yield return Path.Combine(programFilesX86, "AnthropicClaude", "Claude.exe");
        }
    }

    private static bool TryStartShellProcess(string fileName)
    {
        try
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = true
            }) is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task<bool> StartScienceRuntimeAsync()
    {
        if (await IsScienceRuntimeReachableAsync())
        {
            return true;
        }

        if (!File.Exists(RuntimeExecutablePath))
        {
            return false;
        }

        var command = BuildScienceRuntimeCommand();
        var startInfo = new ProcessStartInfo
        {
            FileName = command.FileName,
            Arguments = command.Arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Directory.Exists(runtimeRoot)
                ? runtimeRoot
                : Path.GetDirectoryName(command.FileName) ?? Environment.CurrentDirectory
        };

        foreach (var pair in command.Environment)
        {
            startInfo.Environment[pair.Key] = pair.Value;
        }

        startInfo.Environment["AIUSAGE_CLIENT_KEY"] = LocalClientKey;

        try
        {
            scienceProcess = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusMessage = $"Claude Science runtime 启动失败：{ex.Message}";
            return false;
        }

        return scienceProcess is not null && await WaitForScienceRuntimeAsync();
    }

    private RuntimeCommand BuildScienceRuntimeCommand() =>
        RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.Claude,
            ClaudeSciencePort,
            SelectedClaudeNode.Endpoint,
            allowLan: false);

    private string BuildScienceStartupCommandText()
    {
        var command = BuildScienceRuntimeCommand();
        var builder = new StringBuilder();
        builder.AppendLine("# Claude Science 本机启动命令；使用 AIUsage 为本机配置生成的客户端密钥。");
        foreach (var pair in command.Environment)
        {
            builder.AppendLine($"$env:{pair.Key}='{EscapePowerShellValue(pair.Value)}'");
        }

        builder.AppendLine($"$env:AIUSAGE_CLIENT_KEY='{EscapePowerShellValue(LocalClientKey)}'");
        builder.AppendLine($"$env:ANTHROPIC_BASE_URL='http://127.0.0.1:{ClaudeSciencePort}'");
        builder.AppendLine($"& '{EscapePowerShellValue(command.FileName)}'");
        return builder.ToString().TrimEnd();
    }

    private static async Task<bool> WaitForScienceRuntimeAsync()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (await IsScienceRuntimeReachableAsync())
            {
                return true;
            }

            await Task.Delay(250);
        }

        return false;
    }

    private static async Task<bool> IsScienceRuntimeReachableAsync()
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", ClaudeSciencePort).WaitAsync(TimeSpan.FromMilliseconds(700));
            return true;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ObjectDisposedException)
        {
            return false;
        }
    }

    private void SetScienceRuntimeLive(bool isLive)
    {
        scienceLive = isLive;
        RaiseScienceProperties();
    }

    private void ActivateClaudeNode(ClaudeNodeItem node)
    {
        var previous = suppressUiEvents;
        suppressUiEvents = true;
        foreach (var item in ClaudeNodes)
        {
            item.IsChosen = item == node;
        }

        SelectedClaudeNode = node;
        suppressUiEvents = previous;
        RaiseClaudeSummaryProperties();
    }

    private ClaudeNodeStoreResult LoadClaudeNodeStore()
    {
        var emptyStore = new ClaudeNodeStore();
        if (!File.Exists(claudeNodeStorePath))
        {
            return new ClaudeNodeStoreResult(emptyStore, false, null);
        }

        try
        {
            var json = File.ReadAllText(claudeNodeStorePath);
            var store = JsonSerializer.Deserialize<ClaudeNodeStore>(json, JsonOptions) ?? new ClaudeNodeStore();
            store.Nodes ??= [];
            return new ClaudeNodeStoreResult(store, true, null);
        }
        catch (Exception ex)
        {
            return new ClaudeNodeStoreResult(emptyStore, false, ex.Message);
        }
    }

    private void ApplyStoreSettings(ClaudeNodeStore store)
    {
        localClientKey = NormalizeLocalClientKey(store.LocalClientKey);
        ClaudeGlobalProxyEnabled = store.GlobalProxyEnabled;
        desktopAttached = store.DesktopAttached;
        DesktopPort = NormalizeDesktopPort(store.DesktopPort);
        DesktopModelMode = NormalizeDesktopModelMode(store.DesktopModelMode);
        RaiseDesktopProperties();
    }

    private void LoadClaudeNodes(ClaudeNodeStore store)
    {
        var previous = suppressUiEvents;
        suppressUiEvents = true;
        try
        {
            foreach (var node in ClaudeNodes)
            {
                node.PropertyChanged -= ClaudeNode_PropertyChanged;
            }

            ClaudeNodes.Clear();
            var records = store.Nodes ?? [];
            var nodes = records.Count > 0
                ? records.Select(CreateNodeFromRecord).ToList()
                : CreateTemplateNodes();

            foreach (var node in nodes)
            {
                AddTrackedClaudeNode(node);
            }

            ApplyLoadedSelection(store.SelectedNodeId);
            UpdateCustomNodeSerial();
            RefreshDesktopModels();
        }
        finally
        {
            suppressUiEvents = previous;
        }

        RaiseClaudeSummaryProperties();
    }

    private bool TrySaveClaudeNodeStore()
    {
        try
        {
            SaveClaudeNodeStore();
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存 Claude 节点配置失败：{ex.Message}";
            return false;
        }
    }

    private void SaveClaudeNodeStore()
    {
        Directory.CreateDirectory(settingsDirectory);
        var store = new ClaudeNodeStore
        {
            Version = ClaudeNodeStoreVersion,
            SelectedNodeId = SelectedClaudeNode.Id,
            GlobalProxyEnabled = ClaudeGlobalProxyEnabled,
            DesktopAttached = desktopAttached,
            DesktopPort = DesktopPort,
            DesktopModelMode = DesktopModelMode,
            LocalClientKey = LocalClientKey,
            Nodes = ClaudeNodes.Select(CreateRecordFromNode).ToList()
        };

        File.WriteAllText(claudeNodeStorePath, JsonSerializer.Serialize(store, JsonOptions));
    }

    private static ClaudeNodeStoreRecord CreateRecordFromNode(ClaudeNodeItem node)
    {
        return new ClaudeNodeStoreRecord
        {
            Id = node.Id,
            Name = node.Name,
            Endpoint = node.Endpoint,
            ProtocolBadge = node.ProtocolBadge,
            Description = node.Description,
            Requests = node.Requests,
            Cost = node.Cost,
            HasLocalUsage = node.HasLocalUsage,
            AccentKey = node.AccentKey,
            ModelTags = node.ModelTags.ToList(),
            IsChosen = node.IsChosen,
            TestSummary = node.TestSummary,
            TestState = node.TestState
        };
    }

    private static ClaudeNodeItem CreateNodeFromRecord(ClaudeNodeStoreRecord record)
    {
        var accentKey = NormalizeAccentKey(record.AccentKey);
        var models = (record.ModelTags ?? [])
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .ToList();
        if (models.Count == 0)
        {
            models.Add("claude-model-template");
        }

        var node = new ClaudeNodeItem(
            NonEmpty(record.Id, $"claude-node-{Guid.NewGuid():N}"),
            NonEmpty(record.Name, "Claude 本机节点"),
            NonEmpty(record.Endpoint, $"http://127.0.0.1:{ClaudeCodePort}/v1"),
            NonEmpty(record.ProtocolBadge, "Anthropic · 本机配置"),
            NonEmpty(record.Description, "本机 Claude 节点配置，状态来自本机 JSON。"),
            Math.Max(0, record.Requests),
            double.IsNaN(record.Cost) ? 0 : Math.Max(0, record.Cost),
            BrushForAccent(accentKey),
            models,
            accentKey,
            record.HasLocalUsage || record.Requests > 0 || record.Cost > 0);

        node.IsChosen = record.IsChosen;
        node.TestSummary = NonEmpty(record.TestSummary, "未测试");
        node.TestState = NormalizeTestState(record.TestState);
        return node;
    }

    private void ApplyLoadedSelection(string? selectedNodeId)
    {
        var selected = string.IsNullOrWhiteSpace(selectedNodeId)
            ? null
            : ClaudeNodes.FirstOrDefault(node => string.Equals(node.Id, selectedNodeId, StringComparison.OrdinalIgnoreCase));
        selected ??= ClaudeNodes.FirstOrDefault(node => node.IsChosen) ?? ClaudeNodes.First();
        SelectedClaudeNode = selected;
    }

    private void UpdateCustomNodeSerial()
    {
        var maxSerial = ClaudeNodes
            .Select(node => node.Id.StartsWith("custom-claude-", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(node.Id["custom-claude-".Length..], out var serial)
                    ? serial
                    : 0)
            .DefaultIfEmpty(0)
            .Max();
        customNodeSerial = Math.Max(1, maxSerial + 1);
    }

    private void RefreshDesktopModels()
    {
        DesktopModels.Clear();
        var models = SelectedClaudeNode.ModelTags
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (models.Count == 0)
        {
            DesktopModels.Add(new DesktopModelItem(
                "来自选中节点模型/模板",
                "未发现模型；可在 aiusage-claude-nodes.json 中配置 modelTags。",
                false,
                ClaudeBrushes.Gray));
            return;
        }

        foreach (var model in models)
        {
            DesktopModels.Add(new DesktopModelItem(
                DesktopModelDisplayName(model),
                $"来自选中节点模型/模板：{model}",
                false,
                SelectedClaudeNode.AccentBrush));
        }
    }

    private void AddTrackedClaudeNode(ClaudeNodeItem node)
    {
        ClaudeNodes.Add(node);
        node.PropertyChanged += ClaudeNode_PropertyChanged;
    }

    private void InsertTrackedClaudeNode(int index, ClaudeNodeItem node)
    {
        ClaudeNodes.Insert(index, node);
        node.PropertyChanged += ClaudeNode_PropertyChanged;
    }

    private void ClaudeNode_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ClaudeNodeItem.IsChosen)
            or nameof(ClaudeNodeItem.RequestText)
            or nameof(ClaudeNodeItem.CostText)
            or nameof(ClaudeNodeItem.TestSummary)
            or nameof(ClaudeNodeItem.TestState))
        {
            RaiseClaudeSummaryProperties();
        }

        if (!suppressUiEvents &&
            (e.PropertyName is nameof(ClaudeNodeItem.IsChosen)
                or nameof(ClaudeNodeItem.TestSummary)
                or nameof(ClaudeNodeItem.TestState)))
        {
            TrySaveClaudeNodeStore();
        }
    }

    private string BuildInitialStatusMessage(ClaudeNodeStoreResult result)
    {
        if (result.Loaded && result.Store.Nodes.Count > 0)
        {
            return $"已从 {DisplayPath(claudeNodeStorePath)} 读取本机 Claude 节点配置。";
        }

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            return $"读取 {DisplayPath(claudeNodeStorePath)} 失败，已提供模板：{result.Error}";
        }

        return $"本机未发现节点配置，已提供模板：{DisplayPath(claudeNodeStorePath)}。新增、选择或应用配置后会保存。";
    }

    private string RuntimeExecutablePath => Path.Combine(runtimeRoot, "cliproxyapi.exe");
    private string ClaudeSettingsPath => Path.Combine(claudeRoot, "settings.json");
    private string ClaudeSettingsBackupPath => Path.Combine(claudeRoot, "settings.json.aiusage.bak");

    private async Task ApplyClaudeCodeConfigAsync(ClaudeNodeItem node)
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.Claude,
            ClaudeCodePort,
            node.Endpoint,
            allowLan: false);

        await ManagedConfigBlock.ApplyWithBackupAsync(
            ClaudeSettingsPath,
            ClaudeSettingsBackupPath,
            "ClaudeCodeProxy",
            BuildManagedRuntimeBlock(
                command,
                node.Name,
                $"http://127.0.0.1:{ClaudeCodePort}",
                "claude-code",
                LocalClientKey));

        StatusMessage = $"全局代理已启用，Claude Code 路由指向 {node.Name}；settings.json 已写入 {DisplayPath(ClaudeSettingsPath)}，使用本机配置密钥。";
    }

    private async Task ApplyClaudeDesktopProfileAsync(ClaudeNodeItem node)
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.Claude,
            (int)DesktopPort,
            node.Endpoint,
            allowLan: false);

        await ManagedConfigBlock.ApplyWithBackupAsync(
            ClaudeSettingsPath,
            ClaudeSettingsBackupPath,
            "ClaudeDesktopProxy",
            BuildManagedRuntimeBlock(
                command,
                node.Name,
                $"https://127.0.0.1:{DesktopPort:0}/claude-desktop",
                "claude-desktop",
                LocalClientKey));
    }

    private string BuildClaudeEnvironmentText(ClaudeNodeItem node, int port)
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.Claude,
            port,
            node.Endpoint,
            allowLan: false);

        return string.Join(Environment.NewLine,
            command.Environment.Select(pair => $"{pair.Key}={pair.Value}")
                .Concat([
                    $"ANTHROPIC_BASE_URL=http://127.0.0.1:{port}",
                    $"ANTHROPIC_AUTH_TOKEN={LocalClientKey}",
                    "claude"
                ]));
    }

    private static string BuildManagedRuntimeBlock(
        RuntimeCommand command,
        string nodeName,
        string proxyEndpoint,
        string clientName,
        string clientKey)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"client = \"{EscapeConfigValue(clientName)}\"");
        builder.AppendLine($"node = \"{nodeName}\"");
        builder.AppendLine($"proxy_endpoint = \"{EscapeConfigValue(proxyEndpoint)}\"");
        builder.AppendLine($"client_key = \"{EscapeConfigValue(clientKey)}\"");
        builder.AppendLine($"executable = \"{command.FileName}\"");
        foreach (var pair in command.Environment)
        {
            builder.AppendLine($"env.{pair.Key} = \"{EscapeConfigValue(pair.Value)}\"");
        }

        return builder.ToString();
    }

    private static string EscapeConfigValue(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string EscapePowerShellValue(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private static string DisplayPath(string path) => path.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~", StringComparison.OrdinalIgnoreCase);

    private static bool TryCreateHttpProbeUri(string endpoint, out Uri? probeUri, out string validationError)
    {
        probeUri = null;
        validationError = string.Empty;

        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var candidate))
        {
            validationError = "节点 Endpoint 不是有效 URL。";
            return false;
        }

        if (candidate.Scheme is not "http" and not "https")
        {
            validationError = "节点 Endpoint 必须使用 http 或 https。";
            return false;
        }

        probeUri = candidate;
        return true;
    }

    private static string FormatHttpStatus(HttpResponseMessage response)
    {
        var reason = string.IsNullOrWhiteSpace(response.ReasonPhrase)
            ? response.StatusCode.ToString()
            : response.ReasonPhrase;
        return $"{(int)response.StatusCode} {reason}";
    }

    private static string NormalizeLocalClientKey(string? clientKey)
    {
        var trimmed = clientKey?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return CreateLocalClientKey();
        }

        return IsLegacySharedClientKey(trimmed)
            ? CreateLocalClientKey()
            : trimmed;
    }

    private static string CreateLocalClientKey() =>
        $"aiusage-local-{Guid.NewGuid():N}";

    private static bool IsLegacySharedClientKey(string clientKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientKey.Trim())));
        return LegacySharedClientKeyHashes.Contains(hash, StringComparer.Ordinal);
    }

    private void RaiseClaudeSummaryProperties()
    {
        OnPropertyChanged(nameof(ClaudeNodeCountText));
        OnPropertyChanged(nameof(ChosenClaudeRouteText));
        OnPropertyChanged(nameof(ClaudeRequestCountText));
        OnPropertyChanged(nameof(ClaudeCostText));
        OnPropertyChanged(nameof(ClaudeGlobalProxyText));
        OnPropertyChanged(nameof(SelectedClaudeNode));
    }

    private void RaiseTabProperties()
    {
        OnPropertyChanged(nameof(CodeSectionVisibility));
        OnPropertyChanged(nameof(DesktopSectionVisibility));
        OnPropertyChanged(nameof(ScienceSectionVisibility));
        OnPropertyChanged(nameof(CodeTabAccentBrush));
        OnPropertyChanged(nameof(DesktopTabAccentBrush));
        OnPropertyChanged(nameof(ScienceTabAccentBrush));
        OnPropertyChanged(nameof(CodeTabBackgroundBrush));
        OnPropertyChanged(nameof(DesktopTabBackgroundBrush));
        OnPropertyChanged(nameof(ScienceTabBackgroundBrush));
        OnPropertyChanged(nameof(CodeTabIconBackgroundBrush));
        OnPropertyChanged(nameof(DesktopTabIconBackgroundBrush));
        OnPropertyChanged(nameof(ScienceTabIconBackgroundBrush));
        OnPropertyChanged(nameof(CodeTabBorderBrush));
        OnPropertyChanged(nameof(DesktopTabBorderBrush));
        OnPropertyChanged(nameof(ScienceTabBorderBrush));
    }

    private void RaiseDesktopProperties()
    {
        OnPropertyChanged(nameof(DesktopStatusText));
        OnPropertyChanged(nameof(DesktopStatusGlyph));
        OnPropertyChanged(nameof(DesktopConnectionButtonText));
        OnPropertyChanged(nameof(DesktopConnectionGlyph));
        OnPropertyChanged(nameof(DesktopStatusBrush));
        OnPropertyChanged(nameof(DesktopStatusBackgroundBrush));
        OnPropertyChanged(nameof(DesktopHeroBorderBrush));
    }

    private void RaiseScienceProperties()
    {
        OnPropertyChanged(nameof(ScienceStatusText));
        OnPropertyChanged(nameof(ScienceStatusGlyph));
        OnPropertyChanged(nameof(ScienceStatusBrush));
        OnPropertyChanged(nameof(ScienceStatusBackgroundBrush));
        OnPropertyChanged(nameof(ScienceHeroBorderBrush));
        OnPropertyChanged(nameof(ScienceUsageText));
    }

    private static IReadOnlyList<ClaudeNodeItem> CreateTemplateNodes()
    {
        return
        [
            new ClaudeNodeItem(
                "claude-code-template",
                "Claude Code 模板",
                $"http://127.0.0.1:{ClaudeCodePort}/v1",
                "Anthropic · 本机配置模板",
                "本机配置模板；未发现节点 JSON 时显示，启用前不会显示用量、费用或健康状态。",
                0,
                0,
                ClaudeBrushes.Indigo,
                ["claude-sonnet-template", "claude-haiku-template"],
                "indigo",
                hasLocalUsage: false)
            {
                IsChosen = true
            },
            new ClaudeNodeItem(
                "openrouter-claude-template",
                "OpenRouter Claude 模板",
                "https://openrouter.ai/api/v1",
                "OpenAI 兼容 · 配置模板",
                "本机配置模板；填入真实密钥或上游代理策略后再应用到 Code 或 Desktop。",
                0,
                0,
                ClaudeBrushes.Green,
                ["anthropic/claude-template", "fallback-model-template"],
                "green",
                hasLocalUsage: false),
            new ClaudeNodeItem(
                "local-claude-template",
                "本机模型模板",
                "http://127.0.0.1:11434/v1",
                "本机回环 · 配置模板",
                "本机配置模板；只有本机 JSON 记录或实际检测结果写入后才会显示状态。",
                0,
                0,
                ClaudeBrushes.Blue,
                ["local-claude-template", "local-coder-template"],
                "blue",
                hasLocalUsage: false)
        ];
    }

    private static double NormalizeDesktopPort(double port)
    {
        if (double.IsNaN(port))
        {
            return DefaultDesktopPort;
        }

        var rounded = Math.Round(port);
        return rounded is >= 1024 and <= 65535 ? rounded : DefaultDesktopPort;
    }

    private static string NormalizeDesktopModelMode(string? mode) =>
        string.Equals(mode?.Trim(), NodeDesktopModelMode, StringComparison.Ordinal)
            ? NodeDesktopModelMode
            : DefaultDesktopModelMode;

    private static string NormalizeAccentKey(string? accentKey)
    {
        return accentKey?.Trim().ToLowerInvariant() switch
        {
            "indigo" => "indigo",
            "desktop" => "desktop",
            "science" => "science",
            "blue" => "blue",
            "green" => "green",
            "gray" => "gray",
            _ => "blue"
        };
    }

    private static SolidColorBrush BrushForAccent(string accentKey) =>
        accentKey switch
        {
            "indigo" => ClaudeBrushes.Indigo,
            "desktop" => ClaudeBrushes.ClaudeDesktop,
            "science" => ClaudeBrushes.Science,
            "green" => ClaudeBrushes.Green,
            "gray" => ClaudeBrushes.Gray,
            _ => ClaudeBrushes.Blue
        };

    private static string NormalizeTestState(string? state)
    {
        return state?.Trim().ToLowerInvariant() switch
        {
            TestStateSucceeded => TestStateSucceeded,
            TestStateFailed => TestStateFailed,
            _ => TestStateUntested
        };
    }

    private static SolidColorBrush TestBrushForState(string state) =>
        state switch
        {
            TestStateSucceeded => ClaudeBrushes.Green,
            TestStateFailed => ClaudeBrushes.Gray,
            _ => ClaudeBrushes.Gray
        };

    private static string NonEmpty(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string DesktopModelDisplayName(string model) =>
        $"来自选中节点模型/模板 · {model}";

    private static string FormatCurrency(double value) =>
        value <= 0 ? "未记录" : $"${value:0.00}";

    private sealed record ClaudeNodeStoreResult(ClaudeNodeStore Store, bool Loaded, string? Error);

    private sealed class ClaudeNodeStore
    {
        public int Version { get; set; } = ClaudeNodeStoreVersion;
        public string SelectedNodeId { get; set; } = string.Empty;
        public bool GlobalProxyEnabled { get; set; }
        public bool DesktopAttached { get; set; }
        public double DesktopPort { get; set; } = DefaultDesktopPort;
        public string DesktopModelMode { get; set; } = DefaultDesktopModelMode;
        public string LocalClientKey { get; set; } = string.Empty;
        public List<ClaudeNodeStoreRecord> Nodes { get; set; } = new();
    }

    private sealed class ClaudeNodeStoreRecord
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Endpoint { get; set; } = string.Empty;
        public string ProtocolBadge { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int Requests { get; set; }
        public double Cost { get; set; }
        public bool HasLocalUsage { get; set; }
        public string AccentKey { get; set; } = "blue";
        public List<string> ModelTags { get; set; } = new();
        public bool IsChosen { get; set; }
        public string TestSummary { get; set; } = "未测试";
        public string TestState { get; set; } = TestStateUntested;
    }

    private SolidColorBrush TabBackground(string product, SolidColorBrush accent)
    {
        return selectedProduct == product
            ? ClaudeBrushes.WithOpacity(accent, 0.12)
            : ClaudeBrushes.Transparent;
    }

    private SolidColorBrush TabIconBackground(string product, SolidColorBrush accent)
    {
        return selectedProduct == product
            ? ClaudeBrushes.WithOpacity(accent, 0.16)
            : ClaudeBrushes.WithOpacity(ClaudeBrushes.Gray, 0.10);
    }

    private SolidColorBrush TabBorder(string product, SolidColorBrush accent)
    {
        return selectedProduct == product
            ? ClaudeBrushes.WithOpacity(accent, 0.36)
            : ClaudeBrushes.WithOpacity(ClaudeBrushes.Gray, 0.14);
    }

    private SolidColorBrush TabAccent(string product, SolidColorBrush accent)
    {
        return selectedProduct == product ? accent : ClaudeBrushes.Gray;
    }

    private static void CopyToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private static bool TryCopyToClipboard(string text)
    {
        try
        {
            CopyToClipboard(text);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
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

    public sealed class ClaudeNodeItem : ClaudeNotifyModel
    {
        private bool isChosen;
        private string testSummary = "未测试";
        private string testState = TestStateUntested;
        private SolidColorBrush testBrush = ClaudeBrushes.Gray;
        private readonly int requests;
        private readonly double cost;

        public ClaudeNodeItem(
            string id,
            string name,
            string endpoint,
            string protocolBadge,
            string description,
            int requests,
            double cost,
            SolidColorBrush accentBrush,
            IReadOnlyList<string> modelTags,
            string accentKey,
            bool hasLocalUsage)
        {
            Id = id;
            Name = name;
            Endpoint = endpoint;
            ProtocolBadge = protocolBadge;
            Description = description;
            this.requests = Math.Max(0, requests);
            this.cost = double.IsNaN(cost) ? 0 : Math.Max(0, cost);
            AccentBrush = accentBrush;
            AccentKey = NormalizeAccentKey(accentKey);
            AccentSoftBrush = ClaudeBrushes.WithOpacity(accentBrush, 0.13);
            BadgeBackgroundBrush = ClaudeBrushes.WithOpacity(accentBrush, 0.12);
            BadgeBorderBrush = ClaudeBrushes.WithOpacity(accentBrush, 0.26);
            ModelTags = modelTags;
            HasLocalUsage = hasLocalUsage;
        }

        public string Id { get; }
        public string Name { get; }
        public string Endpoint { get; }
        public string ProtocolBadge { get; }
        public string Description { get; }
        public int Requests => requests;
        public double Cost => cost;
        public bool HasLocalUsage { get; }
        public string AccentKey { get; }
        public SolidColorBrush AccentBrush { get; }
        public SolidColorBrush AccentSoftBrush { get; }
        public SolidColorBrush BadgeBackgroundBrush { get; }
        public SolidColorBrush BadgeBorderBrush { get; }
        public IReadOnlyList<string> ModelTags { get; }
        public string RequestText => HasLocalUsage ? $"{Requests:N0} 次请求" : "未记录";
        public string CostText => HasLocalUsage ? FormatCurrency(Cost) : "未记录";
        public string EnvironmentCommand => $"ANTHROPIC_BASE_URL={Endpoint} claude";
        public SolidColorBrush CardBorderBrush => IsChosen
            ? ClaudeBrushes.WithOpacity(AccentBrush, 0.48)
            : ClaudeBrushes.WithOpacity(ClaudeBrushes.Gray, 0.20);

        public bool IsChosen
        {
            get => isChosen;
            set
            {
                if (SetProperty(ref isChosen, value))
                {
                    OnPropertyChanged(nameof(CardBorderBrush));
                }
            }
        }

        public string TestSummary
        {
            get => testSummary;
            set => SetProperty(ref testSummary, value);
        }

        public string TestState
        {
            get => testState;
            set
            {
                var next = NormalizeTestState(value);
                if (SetProperty(ref testState, next))
                {
                    TestBrush = TestBrushForState(next);
                }
            }
        }

        public SolidColorBrush TestBrush
        {
            get => testBrush;
            private set => SetProperty(ref testBrush, value);
        }

        public void MarkConnectivitySucceeded(string summary)
        {
            TestState = TestStateSucceeded;
            TestSummary = summary;
        }

        public void MarkConnectivityFailed(string summary)
        {
            TestState = TestStateFailed;
            TestSummary = summary;
        }
    }

    public sealed class DesktopModelItem : ClaudeNotifyModel
    {
        private bool supportsOneMillion;

        public DesktopModelItem(string displayName, string modelId, bool supportsOneMillion, SolidColorBrush accentBrush)
        {
            DisplayName = displayName;
            ModelId = modelId;
            this.supportsOneMillion = supportsOneMillion;
            AccentBrush = accentBrush;
            AccentSoftBrush = ClaudeBrushes.WithOpacity(accentBrush, 0.13);
        }

        public string DisplayName { get; }
        public string ModelId { get; }
        public SolidColorBrush AccentBrush { get; }
        public SolidColorBrush AccentSoftBrush { get; }

        public bool SupportsOneMillion
        {
            get => supportsOneMillion;
            set => SetProperty(ref supportsOneMillion, value);
        }
    }

    public abstract class ClaudeNotifyModel : INotifyPropertyChanged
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

    private static class ClaudeBrushes
    {
        public static SolidColorBrush Indigo { get; } = Create(94, 92, 230);
        public static SolidColorBrush ClaudeDesktop { get; } = Create(199, 89, 61);
        public static SolidColorBrush Science { get; } = Create(16, 164, 150);
        public static SolidColorBrush Blue { get; } = Create(52, 120, 246);
        public static SolidColorBrush Green { get; } = Create(31, 166, 89);
        public static SolidColorBrush Gray { get; } = Create(112, 118, 128);
        public static SolidColorBrush Transparent { get; } = Create(0, 0, 0, 0);

        public static SolidColorBrush Create(byte red, byte green, byte blue, double opacity = 1)
        {
            return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), red, green, blue));
        }

        public static SolidColorBrush WithOpacity(SolidColorBrush brush, double opacity)
        {
            var color = brush.Color;
            return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), color.R, color.G, color.B));
        }
    }
}
