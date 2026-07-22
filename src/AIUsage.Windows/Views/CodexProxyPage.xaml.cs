using AIUsage.Core.Models;
using AIUsage.Core.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace AIUsage.Windows.Views;

public sealed partial class CodexProxyPage : Page, INotifyPropertyChanged
{
    private const string CodexNodeStoreFileName = "aiusage-codex-nodes.json";
    private const int CodexNodeStoreVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly HttpClient HealthHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private readonly string settingsDirectory;
    private readonly string runtimeRoot;
    private readonly string codexRoot;
    private readonly string codexNodeStorePath;
    private bool suppressUiEvents = true;
    private string searchText = string.Empty;
    private int customNodeSerial = 1;
    private string statusMessage = "正在读取本机 Codex 节点配置。";
    private bool globalProxyEnabled;
    private double globalPort = 15740;
    private string virtualModel = "codex/default";
    private bool allowLan;
    private bool mergeCommonConfig = true;
    private string lastAppliedText = "未应用";
    private CodexNodeItem? selectedCodexNode;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<CodexSummaryMetric> SummaryMetrics { get; } = new();
    public ObservableCollection<CodexAccountItem> Accounts { get; } = new();
    public ObservableCollection<CodexHealthCheckItem> HealthChecks { get; } = new();
    public ObservableCollection<CodexNodeItem> CodexNodes { get; } = new();
    public ObservableCollection<CodexNodeItem> VisibleNodes { get; } = new();
    public ObservableCollection<CodexModelRouteItem> ModelRoutes { get; } = new();
    public ObservableCollection<CodexLogLineItem> RecentLogs { get; } = new();

    public CodexProxyPage()
    {
        var appPaths = WindowsAppPaths.Create();
        (settingsDirectory, _, _, _, _, _, runtimeRoot, codexRoot, _, _, _) = appPaths;
        codexNodeStorePath = Path.Combine(settingsDirectory, CodexNodeStoreFileName);

        InitializeComponent();

        var storeResult = LoadCodexNodeStore();
        ApplyStoreSettings(storeResult.Store);

        var nodes = storeResult.Store.Nodes.Count > 0
            ? storeResult.Store.Nodes.Select(CreateNodeFromRecord).ToList()
            : CreateTemplateNodes();

        foreach (var node in nodes)
        {
            AddTrackedNode(node);
        }

        ApplyLoadedSelection(storeResult.Store.SelectedNodeId);
        UpdateCustomNodeSerial();

        foreach (var account in CreateAccounts(codexRoot))
        {
            Accounts.Add(account);
        }

        foreach (var check in CreateHealthChecks())
        {
            HealthChecks.Add(check);
        }

        RefreshSelectedHealthText();
        RebuildVisibleNodes();
        RebuildModelRoutes();
        RebuildSummaryMetrics();
        StatusMessage = BuildInitialStatusMessage(storeResult);
        AddLog("配置", StatusMessage, "\uE8FB", storeResult.Loaded ? CodexBrushes.Brand : CodexBrushes.Orange);
        AddLog("路由", $"当前选中 {SelectedCodexNode?.Name ?? "未选择节点"}", "\uE756", CodexBrushes.Blue);

        DataContext = this;
        suppressUiEvents = false;
    }

    public SolidColorBrush BrandBrush => CodexBrushes.Brand;
    public SolidColorBrush BrandSoftBrush => CodexBrushes.WithOpacity(CodexBrushes.Brand, 0.14);
    public SolidColorBrush BrandBorderBrush => CodexBrushes.WithOpacity(CodexBrushes.Brand, 0.32);
    public SolidColorBrush RuntimeBrush => GlobalProxyEnabled ? CodexBrushes.Green : CodexBrushes.Gray;
    public SolidColorBrush RuntimeBadgeBackgroundBrush => CodexBrushes.WithOpacity(RuntimeBrush, 0.12);
    public SolidColorBrush RuntimeBadgeBorderBrush => CodexBrushes.WithOpacity(RuntimeBrush, 0.32);
    public string RuntimeGlyph => GlobalProxyEnabled ? "\uE768" : "\uE71A";
    public string RuntimeStateText => GlobalProxyEnabled ? "运行中" : "已停止";

    public string RuntimeDetailText
    {
        get
        {
            var activeAccount = Accounts.FirstOrDefault(account => account.IsChosen);
            if (activeAccount is not null)
            {
                return $"订阅账号 {activeAccount.Name} 正在作为 Codex 身份来源；节点代理保持可切换。";
            }

            if (GlobalProxyEnabled && ChosenNode is not null)
            {
                return $"固定入口 {GlobalEndpoint} 正在转发到 {ChosenNode.Name}；Codex CLI 可使用复制出的 OPENAI_BASE_URL。";
            }

            return $"全局代理关闭；保留端口 {GlobalPort:0}、节点库和配置片段，应用配置后即可恢复转发。";
        }
    }

    public string GlobalEndpoint => $"http://{GlobalBindHost}:{GlobalPort:0}/v1";
    public string GlobalConfigLine => $"config.toml: provider=aiusage-codex, base_url={GlobalEndpoint}, model={ResolvedVirtualModel}, node={SelectedCodexNode?.Name ?? "未选择"}";
    public string NodeListSummary => $"节点列表 · {VisibleNodes.Count}/{CodexNodes.Count}";

    public string RouteSummary
    {
        get
        {
            if (SelectedCodexNode is null)
            {
                return "选择节点后会展示 Codex 固定模型到上游模型的映射。";
            }

            return $"{ResolvedVirtualModel} 经 {SelectedCodexNode.Name} 映射到 {SelectedCodexNode.DefaultModel}，共 {SelectedCodexNode.Models.Count} 个可选上游模型。";
        }
    }

    public string CommonConfigText
    {
        get
        {
            var lines = new List<string>
            {
                "# AIUsage 托管 Codex 配置",
                "[model_providers.aiusage-codex]",
                "\"name\" = \"AIUsage Codex Proxy\"",
                $"\"base_url\" = \"{GlobalEndpoint}\"",
                "\"env_key\" = \"OPENAI_API_KEY\"",
                string.Empty,
                "[profiles.aiusage-codex]",
                "\"model_provider\" = \"aiusage-codex\"",
                $"\"model\" = \"{ResolvedVirtualModel}\"",
                $"\"approval_policy\" = \"{(GlobalProxyEnabled ? "on-request" : "never")}\""
            };

            if (MergeCommonConfig)
            {
                lines.Add(string.Empty);
                lines.Add("[aiusage.common]");
                lines.Add("\"source\" = \"api-providers\"");
                lines.Add($"\"chosen_node\" = \"{SelectedCodexNode?.Name ?? "none"}\"");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public bool GlobalProxyEnabled
    {
        get => globalProxyEnabled;
        set
        {
            if (SetProperty(ref globalProxyEnabled, value))
            {
                RaiseRuntimeProperties();
                RebuildSummaryMetrics();
            }
        }
    }

    public double GlobalPort
    {
        get => globalPort;
        set
        {
            var normalized = double.IsNaN(value)
                ? 15740
                : Math.Clamp(Math.Round(value), 1024, 65535);

            if (SetProperty(ref globalPort, normalized))
            {
                RaiseConfigurationProperties();
            }
        }
    }

    public string VirtualModel
    {
        get => virtualModel;
        set
        {
            var next = value ?? string.Empty;
            if (SetProperty(ref virtualModel, next))
            {
                RaiseConfigurationProperties();
                RebuildModelRoutes();
            }
        }
    }

    public bool AllowLan
    {
        get => allowLan;
        set
        {
            if (SetProperty(ref allowLan, value))
            {
                RaiseConfigurationProperties();
            }
        }
    }

    public bool MergeCommonConfig
    {
        get => mergeCommonConfig;
        set
        {
            if (SetProperty(ref mergeCommonConfig, value))
            {
                OnPropertyChanged(nameof(CommonConfigText));
            }
        }
    }

    public string LastAppliedText
    {
        get => lastAppliedText;
        private set => SetProperty(ref lastAppliedText, value);
    }

    public CodexNodeItem? SelectedCodexNode
    {
        get => selectedCodexNode;
        set
        {
            if (value is null)
            {
                return;
            }

            if (SetProperty(ref selectedCodexNode, value))
            {
                foreach (var node in CodexNodes)
                {
                    node.IsSelected = node == value;
                }

                RebuildModelRoutes();
                RaiseConfigurationProperties();
            }
        }
    }

    private CodexNodeItem? ChosenNode => CodexNodes.FirstOrDefault(node => node.IsChosen);
    private string GlobalBindHost => AllowLan ? "0.0.0.0" : "127.0.0.1";
    private string ClientEndpoint => $"http://127.0.0.1:{GlobalPort:0}/v1";
    private string ResolvedVirtualModel => string.IsNullOrWhiteSpace(VirtualModel) ? "codex/default" : VirtualModel.Trim();
    private string RuntimeExecutablePath => Path.Combine(runtimeRoot, "cliproxyapi.exe");
    private string CodexConfigPath => Path.Combine(codexRoot, "config.toml");
    private string CodexConfigBackupPath => Path.Combine(codexRoot, "config.toml.aiusage.bak");
    private string CodexAuthPath => Path.Combine(codexRoot, "auth.json");

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        var previouslyChosenAccountId = Accounts.FirstOrDefault(account => account.IsChosen)?.Id;
        ReplaceCollection(Accounts, CreateAccounts(codexRoot));
        RestoreChosenAccount(previouslyChosenAccountId);
        RefreshLocalFileHealthChecks();
        RefreshSelectedHealthText();
        RebuildSummaryMetrics();
        RebuildModelRoutes();
        AddLog("刷新", $"已刷新本机 Codex 配置状态，节点用量仍以 {DisplayPath(codexNodeStorePath)} 为准", "\uE72C", CodexBrushes.Blue);
        StatusMessage = $"Codex 本机状态已刷新 · {DateTime.Now:HH:mm:ss}";
    }

    private void AddNodeButton_Click(object sender, RoutedEventArgs e)
    {
        var serial = customNodeSerial++;
        var node = CodexNodeItem.Create(
            $"custom-codex-{serial}",
            $"Codex 本机节点 {serial}",
            $"http://127.0.0.1:{15760 + serial}/v1",
            "OpenAI 聊天 · 本机代理",
            "新节点已加入本地 Codex 节点库，可测试连通性、复制环境变量或接入全局代理。",
            15760 + serial,
            serial % 2 == 0 ? CodexBrushes.Orange : CodexBrushes.Blue,
            ["gpt-4.1-mini", "o4-mini", "qwen3-coder"],
            0,
            0,
            0,
            0,
            0);

        CodexNodes.Insert(0, node);
        node.PropertyChanged += Node_PropertyChanged;
        SearchBox.Text = string.Empty;
        searchText = string.Empty;
        SelectedCodexNode = node;
        RebuildVisibleNodes();
        RebuildSummaryMetrics();
        TrySaveCodexNodeStore();
        AddLog("节点", $"{node.Name} 已加入 Codex 节点库", "\uE710", node.AccentBrush);
        StatusMessage = $"{node.Name} 已添加并保存到 {DisplayPath(codexNodeStorePath)}；可测试、切换默认模型或应用到全局代理。";
    }

    private async void ApplyConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedCodexNode is null)
        {
            StatusMessage = "请先选择一个 Codex 节点再应用全局代理配置。";
            return;
        }

        try
        {
            ActivateNode(SelectedCodexNode);
            GlobalProxyEnabled = true;
            await ApplyCodexConfigAsync(SelectedCodexNode);
            LastAppliedText = "刚刚应用";
            RefreshSelectedHealthText();
            TrySaveCodexNodeStore();
            AddLog("配置", $"全局代理已应用到 {SelectedCodexNode.Name}", "\uE8FB", CodexBrushes.Green);
            StatusMessage = $"Codex 全局代理已应用：{ClientEndpoint} -> {SelectedCodexNode.Name}，已写入 {DisplayPath(CodexConfigPath)}。";
        }
        catch (Exception ex)
        {
            AddLog("配置", "Codex 配置写入失败", "\uEA39", CodexBrushes.Red);
            StatusMessage = $"写入 {DisplayPath(CodexConfigPath)} 失败：{ex.Message}";
        }
    }

    private void CopyEnvironmentButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(BuildGlobalEnvironmentText());
        AddLog("复制", "已复制 Codex 全局代理环境变量", "\uE8C8", CodexBrushes.Brand);
        StatusMessage = $"已复制环境变量；Codex CLI 将通过 {ClientEndpoint} 使用 {ResolvedVirtualModel}。";
    }

    private async void GlobalProxy_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        try
        {
            if (GlobalProxyEnabled && SelectedCodexNode is not null)
            {
                ActivateNode(SelectedCodexNode);
                await ApplyCodexConfigAsync(SelectedCodexNode);
                TrySaveCodexNodeStore();
                AddLog("运行", $"全局代理已开启，路由到 {SelectedCodexNode.Name}", "\uE768", CodexBrushes.Green);
                StatusMessage = $"全局代理已启用，固定入口为 {GlobalEndpoint}，配置位于 {DisplayPath(CodexConfigPath)}。";
            }
            else
            {
                var previous = suppressUiEvents;
                suppressUiEvents = true;
                foreach (var node in CodexNodes)
                {
                    node.IsChosen = false;
                }

                suppressUiEvents = previous;
                var restored = await RestoreCodexConfigAsync();
                TrySaveCodexNodeStore();
                AddLog("运行", "全局代理已关闭", "\uE71A", CodexBrushes.Gray);
                StatusMessage = restored
                    ? $"全局代理已关闭，已从备份恢复 {DisplayPath(CodexConfigPath)}。"
                    : $"全局代理已关闭；未找到 {DisplayPath(CodexConfigBackupPath)}，节点库和配置片段仍可查看。";
            }

            RaiseRuntimeProperties();
            RebuildSummaryMetrics();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Codex 全局代理配置失败：{ex.Message}";
        }
    }

    private async void GlobalNode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents || sender is not ComboBox { SelectedItem: CodexNodeItem node })
        {
            return;
        }

        SelectedCodexNode = node;
        if (GlobalProxyEnabled)
        {
            try
            {
                ActivateNode(node);
                await ApplyCodexConfigAsync(node);
                TrySaveCodexNodeStore();
                StatusMessage = $"全局代理已热切换到 {node.Name}，{DisplayPath(CodexConfigPath)} 已更新。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"切换 Codex 节点失败：{ex.Message}";
            }
        }
        else
        {
            TrySaveCodexNodeStore();
            StatusMessage = $"已选择 {node.Name}；应用配置后会写入 Codex 全局代理。";
        }

        AddLog("路由", $"当前节点切换为 {node.Name}", "\uE756", node.AccentBrush);
    }

    private void GlobalPort_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (suppressUiEvents)
        {
            return;
        }

        GlobalPort = args.NewValue;
        TrySaveCodexNodeStore();
        StatusMessage = $"Codex 全局代理端口已设为 {GlobalPort:0}。";
    }

    private void VirtualModel_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressUiEvents || sender is not TextBox textBox)
        {
            return;
        }

        VirtualModel = textBox.Text;
        TrySaveCodexNodeStore();
        StatusMessage = $"Codex 虚拟模型名已设为 {ResolvedVirtualModel}。";
    }

    private void AllowLan_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        AddLog("配置", AllowLan ? "全局代理已允许局域网访问" : "全局代理已限制为本机访问", "\uE968", AllowLan ? CodexBrushes.Orange : CodexBrushes.Gray);
        TrySaveCodexNodeStore();
        StatusMessage = AllowLan
            ? "全局代理监听 0.0.0.0，请确认防火墙与网络边界。"
            : "全局代理已限制在 127.0.0.1。";
    }

    private void MergeCommonConfig_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents)
        {
            return;
        }

        AddLog("配置", MergeCommonConfig ? "已合并通用 API 提供商配置" : "已切换为仅 Codex 配置", "\uE713", CodexBrushes.Blue);
        TrySaveCodexNodeStore();
        StatusMessage = MergeCommonConfig
            ? "config.toml 片段会带上 aiusage.common 来源信息。"
            : "config.toml 片段仅包含 Codex provider 和 profile。";
    }

    private void CopyCommonConfigButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(CommonConfigText);
        AddLog("复制", "已复制 Codex config.toml 配置片段", "\uE8C8", CodexBrushes.Brand);
        StatusMessage = "已复制 Codex config.toml 片段。";
    }

    private void RefreshAccountsButton_Click(object sender, RoutedEventArgs e)
    {
        var previouslyChosenAccountId = Accounts.FirstOrDefault(account => account.IsChosen)?.Id;
        ReplaceCollection(Accounts, CreateAccounts(codexRoot));
        RestoreChosenAccount(previouslyChosenAccountId);
        RefreshLocalFileHealthChecks();
        RefreshSelectedHealthText();
        RebuildSummaryMetrics();
        RaiseRuntimeProperties();
        AddLog("账号", "已检查本机 Codex 订阅账号状态", "\uE72C", CodexBrushes.Blue);
        StatusMessage = Accounts.Count == 0
            ? $"本机未发现 Codex 登录档案：{DisplayPath(CodexAuthPath)}；可继续使用节点代理配置。"
            : $"Codex 订阅账号状态已刷新 · {DateTime.Now:HH:mm:ss}";
    }

    private async void AccountChosen_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents || sender is not ToggleSwitch { DataContext: CodexAccountItem account })
        {
            return;
        }

        if (account.IsChosen)
        {
            var previous = suppressUiEvents;
            try
            {
                suppressUiEvents = true;
                foreach (var item in Accounts)
                {
                    item.IsChosen = item == account;
                }

                foreach (var node in CodexNodes)
                {
                    node.IsChosen = false;
                }

                GlobalProxyEnabled = false;
                await RestoreCodexConfigAsync();
                TrySaveCodexNodeStore();
                AddLog("账号", $"{account.Name} 已激活为 Codex 账号来源", "\uE77B", account.AccentBrush);
                StatusMessage = $"已激活订阅账号 {account.Name}；节点全局代理已停用，{DisplayPath(CodexConfigPath)} 已尝试恢复。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"恢复 Codex 配置失败：{ex.Message}";
            }
            finally
            {
                suppressUiEvents = previous;
            }
        }
        else if (!Accounts.Any(item => item.IsChosen))
        {
            TrySaveCodexNodeStore();
            AddLog("账号", $"{account.Name} 已停用", "\uE711", CodexBrushes.Gray);
            StatusMessage = "Codex 订阅账号已停用；可以重新启用全局代理节点。";
        }

        RaiseRuntimeProperties();
        RebuildSummaryMetrics();
    }

    private async void RunHealthChecksButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshLocalFileHealthChecks();
        var isListening = await IsLocalPortListeningAsync((int)GlobalPort);
        SetHealth("port", isListening, isListening ? $"{ClientEndpoint} 正在监听" : $"{ClientEndpoint} 未发现监听");

        if (SelectedCodexNode is not null)
        {
            await TestNodeHealthAsync(SelectedCodexNode);
            SetHealth("node", SelectedCodexNode.HealthSucceeded, $"{SelectedCodexNode.Name} · {SelectedCodexNode.HealthText}");
        }

        RebuildSummaryMetrics();
        TrySaveCodexNodeStore();
        AddLog("健康", "Codex 健康检查已完成", "\uE9D9", CodexBrushes.Green);
        StatusMessage = "Codex 健康检查完成；结果已更新到检查列表和当前节点卡片。";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        searchText = SearchBox.Text.Trim();
        RebuildVisibleNodes();
        StatusMessage = string.IsNullOrWhiteSpace(searchText)
            ? $"当前显示全部 {VisibleNodes.Count} 个 Codex 节点。"
            : $"已按“{searchText}”筛选出 {VisibleNodes.Count} 个 Codex 节点。";
    }

    private void NodeCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CodexNodeItem node })
        {
            return;
        }

        SelectedCodexNode = node;
        TrySaveCodexNodeStore();
        StatusMessage = $"已选中 {node.Name}；模型路由和配置片段已同步更新。";
    }

    private async void NodeChosen_Toggled(object sender, RoutedEventArgs e)
    {
        if (suppressUiEvents || sender is not ToggleSwitch { DataContext: CodexNodeItem node })
        {
            return;
        }

        if (node.IsChosen)
        {
            try
            {
                ActivateNode(node);
                GlobalProxyEnabled = true;
                await ApplyCodexConfigAsync(node);
                TrySaveCodexNodeStore();
                AddLog("路由", $"{node.Name} 已成为 Codex 全局路由", "\uE756", node.AccentBrush);
                StatusMessage = $"{node.Name} 已启用；Codex 全局代理将使用 {node.DefaultModel}，配置已写入 {DisplayPath(CodexConfigPath)}。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"启用 {node.Name} 失败：{ex.Message}";
            }
        }
        else if (!CodexNodes.Any(item => item.IsChosen))
        {
            try
            {
                GlobalProxyEnabled = false;
                await RestoreCodexConfigAsync();
                TrySaveCodexNodeStore();
                AddLog("路由", $"{node.Name} 已停用", "\uE711", CodexBrushes.Gray);
                StatusMessage = $"{node.Name} 已停用；当前没有可用 Codex 节点，{DisplayPath(CodexConfigPath)} 已尝试恢复。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"恢复 Codex 配置失败：{ex.Message}";
            }
        }

        RaiseRuntimeProperties();
        RebuildSummaryMetrics();
    }

    private async void NodeActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: CodexNodeItem node, Tag: string action })
        {
            return;
        }

        SelectedCodexNode = node;
        switch (action)
        {
            case "copy-env":
                CopyToClipboard(BuildNodeEnvironmentText(node));
                AddLog("复制", $"已复制 {node.Name} 的环境变量", "\uE8C8", node.AccentBrush);
                StatusMessage = $"已复制 {node.Name} 的独立 Codex 环境变量。";
                break;
            case "test":
                await TestNodeHealthAsync(node);
                SetHealth("node", node.HealthSucceeded, $"{node.Name} · {node.HealthText}");
                RebuildSummaryMetrics();
                TrySaveCodexNodeStore();
                AddLog("健康", $"{node.Name} 连通性检测：{node.HealthText}", "\uE9D9", node.HealthBrush);
                StatusMessage = $"{node.Name} 连通性检测完成：{node.HealthText}。";
                break;
        }
    }

    private void NodeModel_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressUiEvents || sender is not ComboBox { DataContext: CodexNodeItem node, SelectedItem: string model })
        {
            return;
        }

        node.DefaultModel = model;
        SelectedCodexNode = node;
        RebuildModelRoutes();
        TrySaveCodexNodeStore();
        AddLog("模型", $"{node.Name} 默认模型切换为 {model}", "\uE8EF", node.AccentBrush);
        StatusMessage = $"{node.Name} 默认模型已切换为 {model}。";
    }

    private void CopyRouteSummaryButton_Click(object sender, RoutedEventArgs e)
    {
        CopyToClipboard(RouteSummary);
        AddLog("复制", "已复制 Codex 模型路由摘要", "\uE8C8", CodexBrushes.Brand);
        StatusMessage = "已复制当前 Codex 模型路由摘要。";
    }

    private void ClearLogsButton_Click(object sender, RoutedEventArgs e)
    {
        RecentLogs.Clear();
        StatusMessage = "Codex 日志列表已清空；后续操作会继续记录在此处。";
    }

    private void ActivateNode(CodexNodeItem node)
    {
        var previous = suppressUiEvents;
        suppressUiEvents = true;

        foreach (var account in Accounts)
        {
            account.IsChosen = false;
        }

        foreach (var item in CodexNodes)
        {
            item.IsChosen = item == node;
        }

        SelectedCodexNode = node;
        suppressUiEvents = previous;
        RaiseRuntimeProperties();
        RebuildSummaryMetrics();
    }

    private void AddTrackedNode(CodexNodeItem node)
    {
        CodexNodes.Add(node);
        node.PropertyChanged += Node_PropertyChanged;
    }

    private void Node_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is CodexNodeItem node && node == SelectedCodexNode)
        {
            RebuildModelRoutes();
            RaiseConfigurationProperties();
        }

        if (e.PropertyName is nameof(CodexNodeItem.IsChosen)
            or nameof(CodexNodeItem.DefaultModel)
            or nameof(CodexNodeItem.RequestText)
            or nameof(CodexNodeItem.TokensText)
            or nameof(CodexNodeItem.HealthText))
        {
            RebuildSummaryMetrics();
        }
    }

    private void RebuildVisibleNodes()
    {
        ReplaceCollection(VisibleNodes, CodexNodes.Where(MatchesSearch).ToList());
        OnPropertyChanged(nameof(NodeListSummary));
    }

    private bool MatchesSearch(CodexNodeItem node)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        return node.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.BaseUrl.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.ProviderBadge.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.DefaultModel.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            || node.Models.Any(model => model.Contains(searchText, StringComparison.OrdinalIgnoreCase));
    }

    private void RebuildSummaryMetrics()
    {
        var activeAccount = Accounts.FirstOrDefault(account => account.IsChosen);
        var activeRoute = activeAccount?.Name ?? ChosenNode?.Name ?? "未接入";
        var healthy = HealthChecks.Count(check => check.IsHealthy);
        var requestCount = CodexNodes.Sum(node => node.Requests);
        var tokenCount = CodexNodes.Sum(node => node.TokenCount);
        var cost = CodexNodes.Sum(node => node.Cost);
        var usageDetail = requestCount == 0 ? "未记录用量" : $"{tokenCount:N0} 令牌";
        var costDetail = cost <= 0 ? "未记录费用" : $"来自 {DisplayPath(codexNodeStorePath)}";

        ReplaceCollection(SummaryMetrics,
        [
            CodexSummaryMetric.Create("节点库", CodexNodes.Count.ToString(), $"{VisibleNodes.Count} 个可见", "\uE756", CodexBrushes.Brand),
            CodexSummaryMetric.Create("活跃路由", activeRoute, GlobalProxyEnabled ? "全局代理" : activeAccount is not null ? "订阅账号" : "空闲", "\uE8FB", CodexBrushes.Blue),
            CodexSummaryMetric.Create("今日请求", requestCount.ToString("N0"), usageDetail, "\uE9D5", CodexBrushes.Green),
            CodexSummaryMetric.Create("今日费用", FormatCurrency(cost), costDetail, "\uE8C7", CodexBrushes.Orange),
            CodexSummaryMetric.Create("健康", $"{healthy}/{HealthChecks.Count}", GlobalProxyEnabled ? "代理监听" : "未监听", "\uE9D9", healthy == HealthChecks.Count ? CodexBrushes.Green : CodexBrushes.Gray)
        ]);

        RaiseRuntimeProperties();
    }

    private void RebuildModelRoutes()
    {
        ModelRoutes.Clear();
        var node = SelectedCodexNode;
        if (node is null)
        {
            OnPropertyChanged(nameof(RouteSummary));
            return;
        }

        ModelRoutes.Add(new CodexModelRouteItem(ResolvedVirtualModel, node.DefaultModel, "默认请求", PricingTextFor(node.DefaultModel), true, node.AccentBrush));
        ModelRoutes.Add(new CodexModelRouteItem("codex/fast", node.Models.FirstOrDefault(model => model.Contains("mini", StringComparison.OrdinalIgnoreCase)) ?? node.DefaultModel, "低延迟", PricingTextFor(node.DefaultModel), false, CodexBrushes.Green));
        ModelRoutes.Add(new CodexModelRouteItem("codex/reasoning", node.Models.FirstOrDefault(model => model.Contains("o4", StringComparison.OrdinalIgnoreCase) || model.Contains("sonnet", StringComparison.OrdinalIgnoreCase)) ?? node.DefaultModel, "推理任务", PricingTextFor(node.DefaultModel), false, CodexBrushes.Orange));
        ModelRoutes.Add(new CodexModelRouteItem("codex/local-fallback", node.Models.FirstOrDefault(model => model.Contains("qwen", StringComparison.OrdinalIgnoreCase) || model.Contains("ollama", StringComparison.OrdinalIgnoreCase)) ?? node.DefaultModel, "备用回退", "按节点规则", false, CodexBrushes.Blue));

        OnPropertyChanged(nameof(RouteSummary));
    }

    private void RefreshSelectedHealthText()
    {
        if (SelectedCodexNode is null)
        {
            SetHealth("node", false, "未选择节点");
            return;
        }

        SetHealth("node", SelectedCodexNode.HealthSucceeded, $"{SelectedCodexNode.Name} · {SelectedCodexNode.HealthText}");
    }

    private void SetHealth(string id, bool isHealthy, string detail)
    {
        var item = HealthChecks.FirstOrDefault(check => check.Id == id);
        item?.SetState(isHealthy, detail);
    }

    private void RaiseRuntimeProperties()
    {
        OnPropertyChanged(nameof(RuntimeBrush));
        OnPropertyChanged(nameof(RuntimeBadgeBackgroundBrush));
        OnPropertyChanged(nameof(RuntimeBadgeBorderBrush));
        OnPropertyChanged(nameof(RuntimeGlyph));
        OnPropertyChanged(nameof(RuntimeStateText));
        OnPropertyChanged(nameof(RuntimeDetailText));
        OnPropertyChanged(nameof(GlobalConfigLine));
        OnPropertyChanged(nameof(CommonConfigText));
    }

    private void RaiseConfigurationProperties()
    {
        OnPropertyChanged(nameof(GlobalEndpoint));
        OnPropertyChanged(nameof(GlobalConfigLine));
        OnPropertyChanged(nameof(CommonConfigText));
        OnPropertyChanged(nameof(RouteSummary));
        OnPropertyChanged(nameof(RuntimeDetailText));
    }

    private void RestoreChosenAccount(string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
        {
            return;
        }

        var account = Accounts.FirstOrDefault(item => string.Equals(item.Id, accountId, StringComparison.Ordinal));
        if (account is not null)
        {
            account.IsChosen = true;
        }
    }

    private void AddLog(string category, string message, string glyph, SolidColorBrush accentBrush)
    {
        RecentLogs.Insert(0, new CodexLogLineItem(category, message, glyph, accentBrush));
        while (RecentLogs.Count > 8)
        {
            RecentLogs.RemoveAt(RecentLogs.Count - 1);
        }
    }

    private string BuildGlobalEnvironmentText()
    {
        var apiKeyHint = Accounts.Count == 0
            ? "<请从本机 Codex 登录或供应商控制台生成>"
            : "<本机 Codex 登录令牌或用户自有密钥>";

        return string.Join(Environment.NewLine,
        [
            $"OPENAI_BASE_URL={ClientEndpoint}",
            $"OPENAI_API_KEY={apiKeyHint}",
            $"CODEX_AUTH_FILE={CodexAuthPath}",
            $"CODEX_MODEL={ResolvedVirtualModel}",
            $"AIUSAGE_CODEX_NODE={SelectedCodexNode?.Name ?? "codex-global"}"
        ]);
    }

    private CodexNodeStoreLoadResult LoadCodexNodeStore()
    {
        if (!File.Exists(codexNodeStorePath))
        {
            return new CodexNodeStoreLoadResult(false, false, null, new CodexNodeStoreFile());
        }

        try
        {
            var json = File.ReadAllText(codexNodeStorePath);
            var store = JsonSerializer.Deserialize<CodexNodeStoreFile>(json, JsonOptions) ?? new CodexNodeStoreFile();
            NormalizeStore(store);
            return new CodexNodeStoreLoadResult(true, true, null, store);
        }
        catch (Exception ex)
        {
            return new CodexNodeStoreLoadResult(true, false, ex.Message, new CodexNodeStoreFile());
        }
    }

    private void SaveCodexNodeStore()
    {
        Directory.CreateDirectory(settingsDirectory);

        var store = new CodexNodeStoreFile
        {
            Version = CodexNodeStoreVersion,
            SelectedNodeId = SelectedCodexNode?.Id ?? string.Empty,
            GlobalProxyEnabled = GlobalProxyEnabled,
            GlobalPort = (int)GlobalPort,
            VirtualModel = ResolvedVirtualModel,
            AllowLan = AllowLan,
            MergeCommonConfig = MergeCommonConfig,
            LastAppliedText = LastAppliedText,
            Nodes = CodexNodes.Select(CreateNodeRecord).ToList()
        };

        var json = JsonSerializer.Serialize(store, JsonOptions);
        var temporaryPath = codexNodeStorePath + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, codexNodeStorePath, overwrite: true);
    }

    private bool TrySaveCodexNodeStore()
    {
        try
        {
            SaveCodexNodeStore();
            return true;
        }
        catch (Exception ex)
        {
            AddLog("配置", "Codex 节点 JSON 保存失败", "\uEA39", CodexBrushes.Red);
            StatusMessage = $"保存 {DisplayPath(codexNodeStorePath)} 失败：{ex.Message}";
            return false;
        }
    }

    private void ApplyStoreSettings(CodexNodeStoreFile store)
    {
        globalProxyEnabled = store.GlobalProxyEnabled;
        globalPort = NormalizePort(store.GlobalPort, 15740);
        virtualModel = string.IsNullOrWhiteSpace(store.VirtualModel) ? "codex/default" : store.VirtualModel.Trim();
        allowLan = store.AllowLan;
        mergeCommonConfig = store.MergeCommonConfig;
        lastAppliedText = string.IsNullOrWhiteSpace(store.LastAppliedText) ? "未应用" : store.LastAppliedText.Trim();
    }

    private void ApplyLoadedSelection(string? selectedNodeId)
    {
        selectedCodexNode = CodexNodes.FirstOrDefault(node => string.Equals(node.Id, selectedNodeId, StringComparison.OrdinalIgnoreCase))
            ?? CodexNodes.FirstOrDefault(node => node.IsChosen)
            ?? CodexNodes.FirstOrDefault();

        if (!GlobalProxyEnabled)
        {
            foreach (var node in CodexNodes)
            {
                node.IsChosen = false;
            }
        }
        else if (selectedCodexNode is not null && !CodexNodes.Any(node => node.IsChosen))
        {
            selectedCodexNode.IsChosen = true;
        }

        if (selectedCodexNode is not null)
        {
            selectedCodexNode.IsSelected = true;
        }
    }

    private void UpdateCustomNodeSerial()
    {
        var maxSerial = CodexNodes
            .Select(node => TryReadCustomNodeSerial(node.Id))
            .DefaultIfEmpty(0)
            .Max();

        customNodeSerial = Math.Max(1, maxSerial + 1);
    }

    private string BuildInitialStatusMessage(CodexNodeStoreLoadResult result)
    {
        if (!result.Found)
        {
            return $"本机未发现节点配置，已提供模板；新增、选择或应用后会保存到 {DisplayPath(codexNodeStorePath)}。";
        }

        if (!result.Loaded)
        {
            return $"读取本机节点配置失败，已提供模板；{result.Error}";
        }

        if (result.Store.Nodes.Count == 0)
        {
            return $"本机节点配置为空，已提供模板；新增、选择或应用后会保存到 {DisplayPath(codexNodeStorePath)}。";
        }

        return $"已从 {DisplayPath(codexNodeStorePath)} 读取 {CodexNodes.Count} 个 Codex 节点。";
    }

    private CodexNodeItem CreateNodeFromRecord(CodexNodeRecord record, int index)
    {
        var models = (record.Models ?? [])
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(record.DefaultModel)
            && !models.Contains(record.DefaultModel.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            models.Insert(0, record.DefaultModel.Trim());
        }

        if (models.Count == 0)
        {
            models.Add("gpt-4.1-mini");
        }

        var node = CodexNodeItem.Create(
            string.IsNullOrWhiteSpace(record.Id) ? $"codex-node-{index + 1}" : record.Id.Trim(),
            string.IsNullOrWhiteSpace(record.Name) ? $"Codex 本机节点 {index + 1}" : record.Name.Trim(),
            string.IsNullOrWhiteSpace(record.BaseUrl) ? "http://127.0.0.1:15740/v1" : record.BaseUrl.Trim(),
            string.IsNullOrWhiteSpace(record.ProviderBadge) ? "本机配置" : record.ProviderBadge.Trim(),
            string.IsNullOrWhiteSpace(record.Description) ? "从本机 Codex 节点 JSON 读取。" : record.Description.Trim(),
            NormalizePort(record.ProxyPort, 15741 + index),
            BrushForAccent(record.Accent),
            models,
            Math.Max(0, record.Requests),
            Math.Max(0, record.SuccessfulRequests),
            Math.Max(0, record.FailedRequests),
            Math.Max(0, record.TokenCount),
            Math.Max(0, record.Cost));

        node.DefaultModel = string.IsNullOrWhiteSpace(record.DefaultModel) ? models[0] : record.DefaultModel.Trim();
        node.IsChosen = record.IsChosen;
        node.HealthSucceeded = record.HealthSucceeded && !string.Equals(record.HealthText, "未测试", StringComparison.Ordinal);
        node.HealthText = string.IsNullOrWhiteSpace(record.HealthText) ? "未测试" : record.HealthText.Trim();
        return node;
    }

    private CodexNodeRecord CreateNodeRecord(CodexNodeItem node) =>
        new()
        {
            Id = node.Id,
            Name = node.Name,
            BaseUrl = node.BaseUrl,
            ProviderBadge = node.ProviderBadge,
            Description = node.Description,
            ProxyPort = node.ProxyPort,
            Accent = AccentKeyFor(node.AccentBrush),
            Models = node.Models.ToList(),
            DefaultModel = node.DefaultModel,
            IsChosen = node.IsChosen,
            Requests = node.Requests,
            SuccessfulRequests = node.SuccessfulRequests,
            FailedRequests = node.FailedRequests,
            TokenCount = node.TokenCount,
            Cost = node.Cost,
            HealthSucceeded = node.HealthSucceeded,
            HealthText = node.HealthText
        };

    private async Task TestNodeHealthAsync(CodexNodeItem node)
    {
        if (!Uri.TryCreate(node.BaseUrl, UriKind.Absolute, out var uri))
        {
            node.MarkTested(false, "失败 · Base URL 无效");
            return;
        }

        try
        {
            var stopwatch = Stopwatch.StartNew();
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await HealthHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            stopwatch.Stop();

            var statusCode = (int)response.StatusCode;
            var reachable = statusCode < 500;
            var label = response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                ? $"HTTP {statusCode} 需鉴权"
                : $"HTTP {statusCode}";
            node.MarkTested(reachable, $"{label} · {stopwatch.ElapsedMilliseconds}ms");
        }
        catch (Exception ex)
        {
            node.MarkTested(false, $"失败 · {ex.GetType().Name}");
        }
    }

    private async Task<bool> IsLocalPortListeningAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(750));
            await client.ConnectAsync("127.0.0.1", port, timeout.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private void RefreshLocalFileHealthChecks()
    {
        var codexExists = Directory.Exists(codexRoot);
        SetHealth(".codex", codexExists, codexExists ? $"目录存在 · {DisplayPath(codexRoot)}" : $"未发现目录 · {DisplayPath(codexRoot)}");

        var configExists = File.Exists(CodexConfigPath);
        SetHealth("config", configExists, configExists ? $"本机存在 {DisplayPath(CodexConfigPath)}" : $"未发现 {DisplayPath(CodexConfigPath)}");

        var authExists = File.Exists(CodexAuthPath);
        SetHealth("auth", authExists, authExists ? $"本机存在 {DisplayPath(CodexAuthPath)}" : $"未发现 {DisplayPath(CodexAuthPath)}");
    }

    private async Task ApplyCodexConfigAsync(CodexNodeItem node)
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            RuntimeExecutablePath,
            ProxyTarget.Codex,
            (int)GlobalPort,
            node.BaseUrl,
            AllowLan,
            GlobalBindHost);

        await ManagedConfigBlock.ApplyWithBackupAsync(
            CodexConfigPath,
            CodexConfigBackupPath,
            "CodexProxy",
            BuildCodexManagedBlock(command, node));

        SetHealth("config", true, $"已写入 {DisplayPath(CodexConfigPath)}");
        OnPropertyChanged(nameof(CommonConfigText));
    }

    private async Task<bool> RestoreCodexConfigAsync()
    {
        var restored = await ManagedConfigBlock.RestoreFromBackupAsync(CodexConfigPath, CodexConfigBackupPath);
        SetHealth("config", restored, restored ? $"已恢复 {DisplayPath(CodexConfigPath)}" : $"未找到备份 {DisplayPath(CodexConfigBackupPath)}");
        return restored;
    }

    private string BuildCodexManagedBlock(RuntimeCommand command, CodexNodeItem node)
    {
        var builder = new StringBuilder();
        builder.AppendLine("[model_providers.aiusage-codex]");
        builder.AppendLine("\"name\" = \"AIUsage Codex Proxy\"");
        builder.AppendLine($"\"base_url\" = \"{EscapeConfigValue(ClientEndpoint)}\"");
        builder.AppendLine("\"env_key\" = \"OPENAI_API_KEY\"");
        builder.AppendLine();
        builder.AppendLine("[profiles.aiusage-codex]");
        builder.AppendLine("\"model_provider\" = \"aiusage-codex\"");
        builder.AppendLine($"\"model\" = \"{EscapeConfigValue(ResolvedVirtualModel)}\"");
        builder.AppendLine();
        builder.AppendLine("[aiusage.runtime]");
        builder.AppendLine($"\"node\" = \"{EscapeConfigValue(node.Name)}\"");
        builder.AppendLine($"\"upstream_base_url\" = \"{EscapeConfigValue(node.BaseUrl)}\"");
        builder.AppendLine($"\"default_model\" = \"{EscapeConfigValue(node.DefaultModel)}\"");
        builder.AppendLine($"\"bind_url\" = \"{EscapeConfigValue(GlobalEndpoint)}\"");
        builder.AppendLine($"\"executable\" = \"{EscapeConfigValue(command.FileName)}\"");
        foreach (var pair in command.Environment)
        {
            builder.AppendLine($"\"env_{pair.Key}\" = \"{EscapeConfigValue(pair.Value)}\"");
        }

        if (MergeCommonConfig)
        {
            builder.AppendLine();
            builder.AppendLine("[aiusage.common]");
            builder.AppendLine("\"source\" = \"api-providers\"");
            builder.AppendLine($"\"chosen_node\" = \"{EscapeConfigValue(node.Name)}\"");
        }

        return builder.ToString();
    }

    private static string EscapeConfigValue(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string DisplayPath(string path) =>
        path.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~", StringComparison.OrdinalIgnoreCase);

    private static string BuildNodeEnvironmentText(CodexNodeItem node)
    {
        return string.Join(Environment.NewLine,
        [
            $"OPENAI_BASE_URL={node.BaseUrl}",
            "OPENAI_API_KEY=<your-api-key>",
            $"CODEX_MODEL={node.DefaultModel}",
            $"AIUSAGE_CODEX_NODE={node.Name}"
        ]);
    }

    private static void CopyToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private static IReadOnlyList<CodexNodeItem> CreateTemplateNodes()
    {
        return
        [
            CodexNodeItem.Create(
                "openai-responses-template",
                "OpenAI Responses 模板",
                "https://api.openai.com/v1",
                "Responses · 本机配置模板",
                "本机配置模板；接入 API Key 或上游代理并应用后才会成为 Codex 路由。",
                15741,
                CodexBrushes.Brand,
                ["gpt-4.1", "gpt-4.1-mini", "o4-mini"],
                0,
                0,
                0,
                0,
                0),
            CodexNodeItem.Create(
                "openrouter-codex-template",
                "OpenRouter Codex 模板",
                "https://openrouter.ai/api/v1",
                "OpenAI 聊天 · 配置模板",
                "本机配置模板；填入真实密钥或代理策略后再启用。",
                15742,
                CodexBrushes.Blue,
                ["openai/gpt-4.1", "anthropic/claude-3.7-sonnet", "google/gemini-2.5-pro"],
                0,
                0,
                0,
                0,
                0),
            CodexNodeItem.Create(
                "local-ollama-template",
                "本机 Ollama 模板",
                "http://127.0.0.1:11434/v1",
                "OpenAI 聊天 · 本机模板",
                "本机配置模板；只有检测或运行本机服务后才会显示连通状态。",
                15743,
                CodexBrushes.Orange,
                ["qwen2.5-coder:32b", "deepseek-coder-v2", "llama3.3:70b"],
                0,
                0,
                0,
                0,
                0)
        ];
    }

    private static IReadOnlyList<CodexAccountItem> CreateAccounts(string codexRoot)
    {
        var authPath = Path.Combine(codexRoot, "auth.json");
        if (!File.Exists(authPath))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(authPath));
            var root = document.RootElement;
            var email = FirstJsonString(root, "email", "user.email", "profile.email", "account.email", "organization.email");
            var name = FirstJsonString(root, "name", "user.name", "profile.name", "account.name", "organization.name");
            var plan = FirstJsonString(root, "plan", "account.plan", "subscription.plan", "subscription.tier", "organization.plan");
            var accountId = FirstJsonString(root, "account_id", "account.id", "user.id", "organization.id", "tokens.account_id");
            var lastRefresh = FirstJsonString(root, "last_refresh", "lastRefresh", "updated_at", "updatedAt", "tokens.updated_at");
            var hasToken = HasAuthValue(root, "access_token", "id_token", "refresh_token", "tokens.access_token", "tokens.id_token", "tokens.refresh_token");
            var hasApiKey = HasAuthValue(root, "OPENAI_API_KEY", "api_key", "apiKey");
            var displayName = string.IsNullOrWhiteSpace(name)
                ? BuildAccountNameFromEmail(email)
                : name;
            var displayEmail = string.IsNullOrWhiteSpace(email)
                ? DisplayPath(authPath)
                : email;
            var displayPlan = string.IsNullOrWhiteSpace(plan)
                ? hasToken
                    ? "Codex CLI 已登录"
                    : hasApiKey ? "API Key 已配置" : "本机登录档案"
                : plan;
            var statusText = hasToken
                ? "已发现登录令牌"
                : hasApiKey ? "已发现本机密钥" : "已发现 auth.json";
            var id = string.IsNullOrWhiteSpace(accountId)
                ? $"local-auth:{authPath}"
                : $"local-auth:{accountId}";

            return
            [
                new CodexAccountItem(
                    id,
                    displayName,
                    displayEmail,
                    displayPlan,
                    statusText,
                    FormatAuthRefreshText(authPath, lastRefresh),
                    hasToken ? CodexBrushes.Brand : CodexBrushes.Blue)
            ];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return
            [
                new CodexAccountItem(
                    $"local-auth:{authPath}",
                    "本机 Codex 登录",
                    DisplayPath(authPath),
                    "登录档案需确认",
                    ex is JsonException ? "auth.json 无法解析" : "auth.json 无法读取",
                    FormatAuthRefreshText(authPath, string.Empty),
                    CodexBrushes.Orange)
            ];
        }
    }

    private static bool HasAuthValue(JsonElement root, params string[] paths) =>
        !string.IsNullOrWhiteSpace(FirstJsonString(root, paths));

    private static string FirstJsonString(JsonElement root, params string[] paths)
    {
        foreach (var path in paths)
        {
            if (TryGetJsonString(root, path, out var value))
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static bool TryGetJsonString(JsonElement root, string path, out string value)
    {
        value = string.Empty;
        var current = root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind != JsonValueKind.Object || !TryGetJsonProperty(current, segment, out var next))
            {
                return false;
            }

            current = next;
        }

        value = current.ValueKind switch
        {
            JsonValueKind.String => current.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => current.ToString(),
            _ => string.Empty
        };

        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryGetJsonProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string BuildAccountNameFromEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "本机 Codex 登录";
        }

        var atIndex = email.IndexOf('@', StringComparison.Ordinal);
        return atIndex > 0 ? email[..atIndex] : email;
    }

    private static string FormatAuthRefreshText(string authPath, string lastRefresh)
    {
        if (DateTimeOffset.TryParse(lastRefresh, out var parsed))
        {
            return $"刷新 {parsed.LocalDateTime:yyyy-MM-dd HH:mm}";
        }

        var lastWrite = File.GetLastWriteTime(authPath);
        return lastWrite == DateTime.MinValue
            ? "本机文件存在"
            : $"更新 {lastWrite:yyyy-MM-dd HH:mm}";
    }

    private IReadOnlyList<CodexHealthCheckItem> CreateHealthChecks()
    {
        var codexExists = Directory.Exists(codexRoot);
        var configExists = File.Exists(CodexConfigPath);
        var authExists = File.Exists(CodexAuthPath);
        var nodeDetail = SelectedCodexNode is null
            ? "未选择节点"
            : $"{SelectedCodexNode.Name} · {SelectedCodexNode.HealthText}";

        return
        [
            new CodexHealthCheckItem(".codex", ".codex 目录", codexExists ? $"目录存在 · {DisplayPath(codexRoot)}" : $"未发现目录 · {DisplayPath(codexRoot)}", codexExists),
            new CodexHealthCheckItem("config", "config.toml", configExists ? $"本机存在 {DisplayPath(CodexConfigPath)}" : $"未发现 {DisplayPath(CodexConfigPath)}", configExists),
            new CodexHealthCheckItem("auth", "auth.json", authExists ? $"本机存在 {DisplayPath(CodexAuthPath)}" : $"未发现 {DisplayPath(CodexAuthPath)}", authExists),
            new CodexHealthCheckItem("port", "代理端口", "未测试", false),
            new CodexHealthCheckItem("node", "选中节点", nodeDetail, SelectedCodexNode?.HealthSucceeded == true)
        ];
    }

    private static void NormalizeStore(CodexNodeStoreFile store)
    {
        store.Version = store.Version <= 0 ? CodexNodeStoreVersion : store.Version;
        store.SelectedNodeId = store.SelectedNodeId?.Trim() ?? string.Empty;
        store.VirtualModel = string.IsNullOrWhiteSpace(store.VirtualModel) ? "codex/default" : store.VirtualModel.Trim();
        store.GlobalPort = NormalizePort(store.GlobalPort, 15740);
        store.LastAppliedText = string.IsNullOrWhiteSpace(store.LastAppliedText) ? "未应用" : store.LastAppliedText.Trim();
        store.Nodes = (store.Nodes ?? [])
            .Where(node => !string.IsNullOrWhiteSpace(node.Name) || !string.IsNullOrWhiteSpace(node.BaseUrl))
            .ToList();
    }

    private static int NormalizePort(int port, int fallback) =>
        port is >= 1024 and <= 65535 ? port : fallback;

    private static int TryReadCustomNodeSerial(string id)
    {
        const string prefix = "custom-codex-";
        return id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(id[prefix.Length..], out var serial)
            ? serial
            : 0;
    }

    private static SolidColorBrush BrushForAccent(string? accent) =>
        accent switch
        {
            "brand" => CodexBrushes.Brand,
            "green" => CodexBrushes.Green,
            "orange" => CodexBrushes.Orange,
            "red" => CodexBrushes.Red,
            "gray" => CodexBrushes.Gray,
            _ => CodexBrushes.Blue
        };

    private static string AccentKeyFor(SolidColorBrush brush)
    {
        if (ReferenceEquals(brush, CodexBrushes.Brand))
        {
            return "brand";
        }

        if (ReferenceEquals(brush, CodexBrushes.Green))
        {
            return "green";
        }

        if (ReferenceEquals(brush, CodexBrushes.Orange))
        {
            return "orange";
        }

        if (ReferenceEquals(brush, CodexBrushes.Red))
        {
            return "red";
        }

        if (ReferenceEquals(brush, CodexBrushes.Gray))
        {
            return "gray";
        }

        return "blue";
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> collection, IEnumerable<T> items)
    {
        collection.Clear();
        foreach (var item in items)
        {
            collection.Add(item);
        }
    }

    private static string PricingTextFor(string model)
    {
        _ = model;
        return "未配置价格";
    }

    private static string FormatCurrency(double value) => value <= 0 ? "未记录" : $"${value:0.00}";

    private sealed record CodexNodeStoreLoadResult(bool Found, bool Loaded, string? Error, CodexNodeStoreFile Store);

    private sealed class CodexNodeStoreFile
    {
        public int Version { get; set; } = CodexNodeStoreVersion;
        public string SelectedNodeId { get; set; } = string.Empty;
        public bool GlobalProxyEnabled { get; set; }
        public int GlobalPort { get; set; } = 15740;
        public string VirtualModel { get; set; } = "codex/default";
        public bool AllowLan { get; set; }
        public bool MergeCommonConfig { get; set; } = true;
        public string LastAppliedText { get; set; } = "未应用";
        public List<CodexNodeRecord> Nodes { get; set; } = new();
    }

    private sealed class CodexNodeRecord
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string BaseUrl { get; set; } = string.Empty;
        public string ProviderBadge { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public int ProxyPort { get; set; }
        public string Accent { get; set; } = "blue";
        public List<string> Models { get; set; } = new();
        public string DefaultModel { get; set; } = string.Empty;
        public bool IsChosen { get; set; }
        public int Requests { get; set; }
        public int SuccessfulRequests { get; set; }
        public int FailedRequests { get; set; }
        public int TokenCount { get; set; }
        public double Cost { get; set; }
        public bool HealthSucceeded { get; set; }
        public string HealthText { get; set; } = "未测试";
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

public sealed class CodexNodeItem : CodexNotifyModel
{
    private bool isChosen;
    private bool isSelected;
    private string defaultModel;
    private int requests;
    private int successfulRequests;
    private int failedRequests;
    private int tokenCount;
    private double cost;
    private bool healthSucceeded;
    private string healthText = "未测试";

    private CodexNodeItem(
        string id,
        string name,
        string baseUrl,
        string providerBadge,
        string description,
        int proxyPort,
        SolidColorBrush accentBrush,
        IReadOnlyList<string> models,
        int requests,
        int successfulRequests,
        int failedRequests,
        int tokenCount,
        double cost)
    {
        Id = id;
        Name = name;
        BaseUrl = baseUrl;
        ProviderBadge = providerBadge;
        Description = description;
        ProxyPort = proxyPort;
        AccentBrush = accentBrush;
        AccentSoftBrush = CodexBrushes.WithOpacity(accentBrush, 0.13);
        BadgeBackgroundBrush = CodexBrushes.WithOpacity(accentBrush, 0.12);
        BadgeBorderBrush = CodexBrushes.WithOpacity(accentBrush, 0.28);
        Models = new ObservableCollection<string>(models);
        defaultModel = Models.FirstOrDefault() ?? "gpt-4.1-mini";
        this.requests = requests;
        this.successfulRequests = successfulRequests;
        this.failedRequests = failedRequests;
        this.tokenCount = tokenCount;
        this.cost = cost;
    }

    public string Id { get; }
    public string Name { get; }
    public string BaseUrl { get; }
    public string ProviderBadge { get; }
    public string Description { get; }
    public int ProxyPort { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush AccentSoftBrush { get; }
    public SolidColorBrush BadgeBackgroundBrush { get; }
    public SolidColorBrush BadgeBorderBrush { get; }
    public ObservableCollection<string> Models { get; }
    public int Requests => requests;
    public int SuccessfulRequests => successfulRequests;
    public int FailedRequests => failedRequests;
    public int TokenCount => tokenCount;
    public double Cost => cost;
    public string RequestText => requests.ToString("N0");
    public string SuccessRateText => requests == 0 ? "-" : $"{(double)successfulRequests / Math.Max(1, successfulRequests + failedRequests) * 100:0.0}%";
    public string TokensText => FormatCompact(tokenCount);
    public string ProxyEndpoint => $"http://127.0.0.1:{ProxyPort}/v1";

    public static CodexNodeItem Create(
        string id,
        string name,
        string baseUrl,
        string providerBadge,
        string description,
        int proxyPort,
        SolidColorBrush accentBrush,
        IReadOnlyList<string> models,
        int requests,
        int successfulRequests,
        int failedRequests,
        int tokenCount,
        double cost)
    {
        return new CodexNodeItem(
            id,
            name,
            baseUrl,
            providerBadge,
            description,
            proxyPort,
            accentBrush,
            models,
            requests,
            successfulRequests,
            failedRequests,
            tokenCount,
            cost);
    }

    public bool IsChosen
    {
        get => isChosen;
        set
        {
            if (SetProperty(ref isChosen, value))
            {
                RaiseStateProperties();
            }
        }
    }

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (SetProperty(ref isSelected, value))
            {
                RaiseStateProperties();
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
                OnPropertyChanged(nameof(DefaultModel));
            }
        }
    }

    public bool HealthSucceeded
    {
        get => healthSucceeded;
        set
        {
            if (SetProperty(ref healthSucceeded, value))
            {
                OnPropertyChanged(nameof(HealthBrush));
            }
        }
    }

    public string HealthText
    {
        get => healthText;
        set
        {
            if (SetProperty(ref healthText, value))
            {
                OnPropertyChanged(nameof(HealthBrush));
            }
        }
    }

    public string StateText => IsChosen ? "全局路由" : IsSelected ? "已选中" : "可切换";
    public SolidColorBrush StateBrush => IsChosen ? CodexBrushes.Green : IsSelected ? AccentBrush : CodexBrushes.Gray;
    public SolidColorBrush StateBackgroundBrush => CodexBrushes.WithOpacity(StateBrush, 0.12);
    public SolidColorBrush StateBorderBrush => CodexBrushes.WithOpacity(StateBrush, 0.28);
    public SolidColorBrush CardBorderBrush => IsChosen
        ? CodexBrushes.WithOpacity(CodexBrushes.Green, 0.50)
        : IsSelected
            ? CodexBrushes.WithOpacity(AccentBrush, 0.46)
            : CodexBrushes.WithOpacity(AccentBrush, 0.22);

    public SolidColorBrush HealthBrush => HealthSucceeded
        ? CodexBrushes.Green
        : HealthText == "未测试"
            ? CodexBrushes.Gray
            : CodexBrushes.Red;

    public void MarkTested(bool succeeded, string nextHealthText)
    {
        HealthSucceeded = succeeded;
        HealthText = string.IsNullOrWhiteSpace(nextHealthText) ? "未测试" : nextHealthText;
    }

    private void RaiseStateProperties()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(StateBackgroundBrush));
        OnPropertyChanged(nameof(StateBorderBrush));
        OnPropertyChanged(nameof(CardBorderBrush));
    }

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

public sealed class CodexAccountItem : CodexNotifyModel
{
    private bool isChosen;
    private string quotaText;
    private string lastRefreshText;

    public CodexAccountItem(string id, string name, string email, string plan, string quotaText, string lastRefreshText, SolidColorBrush accentBrush)
    {
        Id = id;
        Name = name;
        Email = email;
        Plan = plan;
        this.quotaText = quotaText;
        this.lastRefreshText = lastRefreshText;
        AccentBrush = accentBrush;
    }

    public string Id { get; }
    public string Name { get; }
    public string Email { get; }
    public string Plan { get; }
    public SolidColorBrush AccentBrush { get; }
    public string DetailText => $"{Plan} · {quotaText} · {lastRefreshText}";
    public SolidColorBrush BackgroundBrush => CodexBrushes.WithOpacity(IsChosen ? AccentBrush : CodexBrushes.Gray, IsChosen ? 0.14 : 0.08);
    public SolidColorBrush BorderBrush => CodexBrushes.WithOpacity(IsChosen ? AccentBrush : CodexBrushes.Gray, IsChosen ? 0.42 : 0.20);

    public bool IsChosen
    {
        get => isChosen;
        set
        {
            if (SetProperty(ref isChosen, value))
            {
                OnPropertyChanged(nameof(BackgroundBrush));
                OnPropertyChanged(nameof(BorderBrush));
            }
        }
    }

}

public sealed class CodexHealthCheckItem : CodexNotifyModel
{
    private bool isHealthy;
    private string detail;

    public CodexHealthCheckItem(string id, string name, string detail, bool isHealthy)
    {
        Id = id;
        Name = name;
        this.detail = detail;
        this.isHealthy = isHealthy;
    }

    public string Id { get; }
    public string Name { get; }
    public bool IsHealthy => isHealthy;
    public string Detail => detail;
    public string StatusText => IsHealthy ? "正常" : "需确认";
    public string Glyph => IsHealthy ? "\uE73E" : "\uE711";
    public SolidColorBrush StatusBrush => IsHealthy ? CodexBrushes.Green : CodexBrushes.Gray;

    public void SetState(bool healthy, string nextDetail)
    {
        isHealthy = healthy;
        detail = nextDetail;
        OnPropertyChanged(nameof(IsHealthy));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(StatusBrush));
    }
}

public sealed class CodexSummaryMetric
{
    public static CodexSummaryMetric Create(string label, string value, string detail, string glyph, SolidColorBrush accentBrush)
    {
        return new CodexSummaryMetric
        {
            Label = label,
            Value = value,
            Detail = detail,
            Glyph = glyph,
            AccentBrush = accentBrush,
            BackgroundBrush = CodexBrushes.WithOpacity(accentBrush, 0.12),
            BorderBrush = CodexBrushes.WithOpacity(accentBrush, 0.24)
        };
    }

    public string Label { get; private init; } = string.Empty;
    public string Value { get; private init; } = string.Empty;
    public string Detail { get; private init; } = string.Empty;
    public string Glyph { get; private init; } = string.Empty;
    public SolidColorBrush AccentBrush { get; private init; } = CodexBrushes.Brand;
    public SolidColorBrush BackgroundBrush { get; private init; } = CodexBrushes.WithOpacity(CodexBrushes.Brand, 0.12);
    public SolidColorBrush BorderBrush { get; private init; } = CodexBrushes.WithOpacity(CodexBrushes.Brand, 0.24);
}

public sealed class CodexModelRouteItem
{
    public CodexModelRouteItem(string virtualModel, string upstreamModel, string routeMode, string priceText, bool isDefault, SolidColorBrush accentBrush)
    {
        VirtualModel = virtualModel;
        UpstreamModel = upstreamModel;
        RouteMode = routeMode;
        PriceText = priceText;
        IsDefault = isDefault;
        AccentBrush = accentBrush;
        DefaultBackgroundBrush = CodexBrushes.WithOpacity(accentBrush, 0.12);
    }

    public string VirtualModel { get; }
    public string UpstreamModel { get; }
    public string RouteMode { get; }
    public string PriceText { get; }
    public bool IsDefault { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush DefaultBackgroundBrush { get; }
    public Visibility DefaultVisibility => IsDefault ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class CodexLogLineItem
{
    public CodexLogLineItem(string category, string message, string glyph, SolidColorBrush accentBrush)
    {
        Category = category;
        Message = message;
        Glyph = glyph;
        AccentBrush = accentBrush;
        BackgroundBrush = CodexBrushes.WithOpacity(accentBrush, 0.12);
        TimeText = DateTime.Now.ToString("HH:mm:ss");
    }

    public string Category { get; }
    public string Message { get; }
    public string Glyph { get; }
    public SolidColorBrush AccentBrush { get; }
    public SolidColorBrush BackgroundBrush { get; }
    public string TimeText { get; }
}

public abstract class CodexNotifyModel : INotifyPropertyChanged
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

public static class CodexBrushes
{
    public static SolidColorBrush Brand { get; } = Create(24, 170, 128);
    public static SolidColorBrush Blue { get; } = Create(52, 120, 246);
    public static SolidColorBrush Green { get; } = Create(31, 166, 89);
    public static SolidColorBrush Orange { get; } = Create(221, 132, 34);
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
