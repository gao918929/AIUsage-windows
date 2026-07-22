using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AIUsage.Windows.ViewModels;

public sealed class CpaGatewayPageViewModel : ObservableObject
{
    private const string DefaultClientCredentialId = "cpa-default-client-key";
    private const string CpaGatewayProviderId = "cpa-gateway";
    private const string DefaultClientAccountLabel = "默认客户端";

    private readonly WindowsAppPaths paths;
    private readonly WindowsFeatureScanner scanner;
    private readonly ProviderRegistry providerRegistry;
    private readonly List<GatewayModelViewModel> allModels = new();
    private Process? runtimeProcess;
    private bool isRuntimeRunning;
    private string modelQuery = string.Empty;
    private string versionText;
    private string latestVersionText = "等待检测";
    private string lastModelRefreshText;
    private string lastAccountRefreshText;
    private string lastConnectionApplyText = "尚未应用";
    private string statusMessage;
    private string updateStatusText = "未配置在线更新通道；请从官方渠道下载 CLIProxyAPI 后放入运行目录。";
    private double runtimePort = 17860;
    private bool allowLanAccess;
    private bool launchAtLogin;
    private bool autoUpdates = true;

    public CpaGatewayPageViewModel()
        : this(WindowsAppPaths.Create(), ProviderRegistry.CreateDefault())
    {
    }

    internal CpaGatewayPageViewModel(WindowsAppPaths paths, ProviderRegistry providerRegistry)
    {
        this.paths = paths;
        this.providerRegistry = providerRegistry;
        scanner = new WindowsFeatureScanner(paths);

        versionText = DetectInstalledVersionText();
        lastModelRefreshText = "尚未刷新";
        lastAccountRefreshText = "尚未刷新";
        statusMessage = $"CPA 网关已连接 Windows 本机状态，运行目录：{paths.CliProxyApiDirectory}";

        OverviewStats = new ObservableCollection<GatewayStatViewModel>();
        FilteredModels = new ObservableCollection<GatewayModelViewModel>();
        Accounts = new ObservableCollection<GatewayAccountViewModel>();
        ConnectableAccounts = new ObservableCollection<GatewayCandidateAccountViewModel>();
        ManagedApps = new ObservableCollection<GatewayManagedAppViewModel>();
        Endpoints = new ObservableCollection<GatewayEndpointViewModel>();
        ClientKeys = new ObservableCollection<GatewayClientKeyViewModel>();
        InstalledVersions = new ObservableCollection<GatewayInstalledVersionViewModel>();
        RecentLogs = new ObservableCollection<GatewayLogLineViewModel>();

        ReloadWindowsState();
    }

    public ObservableCollection<GatewayStatViewModel> OverviewStats { get; }

    public ObservableCollection<GatewayModelViewModel> FilteredModels { get; }

    public ObservableCollection<GatewayAccountViewModel> Accounts { get; }

    public ObservableCollection<GatewayCandidateAccountViewModel> ConnectableAccounts { get; }

    public ObservableCollection<GatewayManagedAppViewModel> ManagedApps { get; }

    public ObservableCollection<GatewayEndpointViewModel> Endpoints { get; }

    public ObservableCollection<GatewayClientKeyViewModel> ClientKeys { get; }

    public ObservableCollection<GatewayInstalledVersionViewModel> InstalledVersions { get; }

    public ObservableCollection<GatewayLogLineViewModel> RecentLogs { get; }

    public string VersionText
    {
        get => versionText;
        private set => SetProperty(ref versionText, value);
    }

    public string LatestVersionText
    {
        get => latestVersionText;
        private set => SetProperty(ref latestVersionText, value);
    }

    public string RuntimeEndpoint => $"http://127.0.0.1:{RuntimePort:0}";

    public string RuntimeStateText
    {
        get
        {
            if (IsRuntimeRunning)
            {
                return "CPA runtime 已启动";
            }

            return HasGatewayExecutable()
                ? "CLIProxyAPI 已安装，未启动"
                : "未检测到 CLIProxyAPI";
        }
    }

    public string RuntimeActionText => IsRuntimeRunning ? "停止" : "启动";

    public string RuntimeGlyph => IsRuntimeRunning ? "\uE71A" : "\uE768";

    public string RuntimeDetailText
    {
        get
        {
            var command = BuildRuntimeCommand();
            return IsRuntimeRunning
                ? $"本机 · 端口 {RuntimePort:0} · {command.Environment["LAN_MODE"]}"
                : $"运行目录 · {paths.CliProxyApiDirectory}";
        }
    }

    public string ModelCatalogSummary
    {
        get
        {
            if (allModels.Count == 0)
            {
                return $"未检测到本机 CPA 模型目录 · {LastModelRefreshText}";
            }

            return $"{FilteredModels.Count}/{allModels.Count} 个可管理来源 · {LastModelRefreshText}";
        }
    }

    public string AccountSummaryText
    {
        get
        {
            var readyCount = Accounts.Count(account => account.StatusText is "已发现" or "可接入");
            return $"{readyCount}/{Accounts.Count} 个本机来源可用 · {ConnectableAccounts.Count} 个账号可接入 CPA";
        }
    }

    public string ConnectionSummaryText =>
        $"已选 {ManagedApps.Count(app => app.IsSelected)} · 已接 {ManagedApps.Count(app => app.IsConnected)}";

    public bool HasConnectionChanges => ManagedApps.Any(app => app.IsSelected != app.IsConnected);

    public string ClientEndpointOrigin => RuntimeEndpoint;

    public string DiagnosticsDirectory => paths.LogsDirectory;

    public bool HasConfiguredUpdateChannel => false;

    public bool IsRuntimeRunning
    {
        get => isRuntimeRunning;
        set
        {
            if (SetProperty(ref isRuntimeRunning, value))
            {
                OnPropertyChanged(nameof(RuntimeStateText));
                OnPropertyChanged(nameof(RuntimeActionText));
                OnPropertyChanged(nameof(RuntimeGlyph));
                OnPropertyChanged(nameof(RuntimeDetailText));
                OnPropertyChanged(nameof(ModelCatalogSummary));
            }
        }
    }

    public string ModelQuery
    {
        get => modelQuery;
        set
        {
            if (SetProperty(ref modelQuery, value ?? string.Empty))
            {
                RefreshFilteredModels();
            }
        }
    }

    public string LastModelRefreshText
    {
        get => lastModelRefreshText;
        private set
        {
            if (SetProperty(ref lastModelRefreshText, value))
            {
                OnPropertyChanged(nameof(ModelCatalogSummary));
            }
        }
    }

    public string LastAccountRefreshText
    {
        get => lastAccountRefreshText;
        private set => SetProperty(ref lastAccountRefreshText, value);
    }

    public string LastConnectionApplyText
    {
        get => lastConnectionApplyText;
        private set => SetProperty(ref lastConnectionApplyText, value);
    }

    public string StatusMessage
    {
        get => statusMessage;
        private set => SetProperty(ref statusMessage, value);
    }

    public string UpdateStatusText
    {
        get => updateStatusText;
        private set => SetProperty(ref updateStatusText, value);
    }

    public double RuntimePort
    {
        get => runtimePort;
        set
        {
            var normalized = double.IsFinite(value) ? Math.Clamp(Math.Round(value), 1024, 65535) : 17860;
            if (SetProperty(ref runtimePort, normalized))
            {
                OnPropertyChanged(nameof(RuntimeEndpoint));
                OnPropertyChanged(nameof(RuntimeDetailText));
                OnPropertyChanged(nameof(ClientEndpointOrigin));
                foreach (var endpoint in Endpoints)
                {
                    endpoint.Origin = RuntimeEndpoint;
                }
            }
        }
    }

    public bool AllowLanAccess
    {
        get => allowLanAccess;
        set
        {
            if (SetProperty(ref allowLanAccess, value))
            {
                OnPropertyChanged(nameof(RuntimeDetailText));
            }
        }
    }

    public bool LaunchAtLogin
    {
        get => launchAtLogin;
        set => SetProperty(ref launchAtLogin, value);
    }

    public bool AutoUpdates
    {
        get => autoUpdates;
        set => SetProperty(ref autoUpdates, value);
    }

    public void ToggleRuntime()
    {
        if (IsRuntimeRunning)
        {
            StopRuntime();
            return;
        }

        StartRuntime();
    }

    private void StartRuntime()
    {
        if (!HasGatewayExecutable())
        {
            Directory.CreateDirectory(paths.CliProxyApiDirectory);
            IsRuntimeRunning = false;
            StatusMessage = $"未检测到 CLIProxyAPI 运行文件：{paths.CliProxyApiDirectory}。请放入官方 CLIProxyAPI 可执行文件后再启动。";
            ReloadOverviewStats();
            return;
        }

        var command = BuildRuntimeCommand();
        var startInfo = new ProcessStartInfo
        {
            FileName = command.FileName,
            Arguments = command.Arguments,
            WorkingDirectory = Path.GetDirectoryName(command.FileName) ?? paths.CliProxyApiDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var pair in command.Environment)
        {
            startInfo.Environment[pair.Key] = pair.Value;
        }

        try
        {
            if (runtimeProcess is { HasExited: true })
            {
                runtimeProcess.Dispose();
                runtimeProcess = null;
            }

            runtimeProcess = Process.Start(startInfo);
            if (runtimeProcess is null)
            {
                IsRuntimeRunning = false;
                StatusMessage = $"CPA runtime 启动失败：Windows 未返回进程句柄。运行文件：{command.FileName}";
                ReloadOverviewStats();
                return;
            }

            IsRuntimeRunning = !runtimeProcess.HasExited;
            StatusMessage = IsRuntimeRunning
                ? $"已尝试启动 CPA runtime：PID {runtimeProcess.Id}，端口 {RuntimePort:0}，运行文件：{command.FileName}。"
                : $"CPA runtime 启动后立即退出；请检查运行文件和日志目录：{paths.LogsDirectory}。";
        }
        catch (Exception ex) when (IsRuntimeProcessFailure(ex))
        {
            IsRuntimeRunning = false;
            StatusMessage = $"CPA runtime 启动失败：{ex.Message}。运行文件：{command.FileName}";
        }

        ReloadOverviewStats();
    }

    private void StopRuntime()
    {
        if (runtimeProcess is null || runtimeProcess.HasExited)
        {
            runtimeProcess?.Dispose();
            runtimeProcess = null;
            IsRuntimeRunning = false;
            StatusMessage = "未发现由本页面启动的 CPA runtime 进程；没有执行停止操作。";
            ReloadOverviewStats();
            return;
        }

        try
        {
            var processId = runtimeProcess.Id;
            runtimeProcess.Kill(entireProcessTree: true);
            if (runtimeProcess.WaitForExit(3000))
            {
                runtimeProcess.Dispose();
                runtimeProcess = null;
                IsRuntimeRunning = false;
                StatusMessage = $"已停止 CPA runtime 进程：PID {processId}。";
            }
            else
            {
                IsRuntimeRunning = true;
                StatusMessage = $"已向 CPA runtime 发送停止请求，但 PID {processId} 尚未退出。";
            }
        }
        catch (Exception ex) when (IsRuntimeProcessFailure(ex))
        {
            IsRuntimeRunning = runtimeProcess is { HasExited: false };
            StatusMessage = $"CPA runtime 停止失败：{ex.Message}";
        }

        ReloadOverviewStats();
    }

    public void RefreshModels()
    {
        LoadModelCatalog();
        LastModelRefreshText = $"刷新于 {DateTimeOffset.Now:HH:mm}";
        RefreshFilteredModels();
        ReloadOverviewStats();
        StatusMessage = allModels.Count == 0
            ? $"未在 {paths.CliProxyApiDirectory} 检测到 CPA 模型目录；安装或启动 CLIProxyAPI 后再刷新。"
            : "已从 Windows 本机目录刷新 CPA 可管理来源。";
    }

    public void AddAccount()
    {
        Directory.CreateDirectory(paths.ProfilesDirectory);
        Directory.CreateDirectory(paths.CliProxyApiDirectory);
        StatusMessage = $"已准备账号导入目录：{paths.ProfilesDirectory}。将 OAuth 或 API Key 配置放入后点击刷新。";
        ReloadWindowsState();
    }

    public void ProbeAllAccounts()
    {
        foreach (var account in Accounts)
        {
            account.LastCheckedText = File.Exists(account.SourcePath) || Directory.Exists(account.SourcePath)
                ? "刚刚确认"
                : "未发现";
        }

        LastAccountRefreshText = $"检测于 {DateTimeOffset.Now:HH:mm}";
        StatusMessage = "已按 Windows 本机文件状态重新检测账号来源。";
    }

    public void RefreshAccounts()
    {
        LoadAccounts();
        LoadConnectableAccounts();
        LastAccountRefreshText = $"刷新于 {DateTimeOffset.Now:HH:mm}";
        ReloadOverviewStats();
        StatusMessage = "已刷新 CPA 账号来源和可接入账号。";
    }

    public void ConnectCandidate(GatewayCandidateAccountViewModel candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (!ConnectableAccounts.Remove(candidate))
        {
            return;
        }

        Accounts.Insert(0, new GatewayAccountViewModel(
            candidate.ProviderName,
            candidate.Label,
            candidate.Detail,
            "可接入",
            "等待 CPA 发现模型",
            "刚刚选择",
            candidate.SourcePath));

        OnPropertyChanged(nameof(AccountSummaryText));
        StatusMessage = $"已将 {candidate.Label} 标记为待接入 CPA；应用前请确认对应凭据文件仍存在。";
    }

    public void DiscardConnections()
    {
        foreach (var app in ManagedApps)
        {
            app.IsSelected = app.IsConnected;
        }

        StatusMessage = "已恢复为当前检测到的托管接入状态。";
        NotifyConnectionProperties();
    }

    public void ApplyConnections()
    {
        foreach (var app in ManagedApps)
        {
            app.IsConnected = app.IsSelected;
        }

        LastConnectionApplyText = $"应用于 {DateTimeOffset.Now:HH:mm}";
        StatusMessage = "已记录托管接入选择；具体配置写入请在 Codex、Claude、OpenCode 页面执行。";
        NotifyConnectionProperties();
    }

    public void ApplyRuntimeSettings()
    {
        var command = BuildRuntimeCommand();
        StatusMessage = AllowLanAccess
            ? $"运行设置已应用到启动环境，端口 {RuntimePort:0}，绑定 {command.Environment["BIND_HOST"]}。"
            : $"运行设置已应用到启动环境，端口 {RuntimePort:0}，仅本机访问。";
    }

    public async Task RegenerateDefaultClientKeyAsync()
    {
        try
        {
            var clientKey = GenerateClientKey();
            await SaveDefaultClientKeyAsync(clientKey);
            LoadClientKeys();
            LoadAccounts();
            ReloadOverviewStats();
            StatusMessage = $"已生成并保存 CPA 默认客户端密钥到 Windows 受保护凭据：{paths.CredentialsFile}";
        }
        catch (Exception ex) when (IsCredentialStoreFailure(ex))
        {
            LoadClientKeys();
            StatusMessage = $"CPA 默认客户端密钥保存失败：{ex.Message}。凭据文件：{paths.CredentialsFile}";
        }
    }

    public void CheckUpdates()
    {
        LatestVersionText = "未配置";
        UpdateStatusText = $"未配置在线更新通道；本机版本：{VersionText}。请从官方渠道下载 CLIProxyAPI 后放入运行目录。";
        StatusMessage = $"未配置在线更新通道；不会执行假检查。运行目录：{paths.CliProxyApiDirectory}";
    }

    public void OpenRuntimeDirectory()
    {
        Directory.CreateDirectory(paths.CliProxyApiDirectory);
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = paths.CliProxyApiDirectory,
                UseShellExecute = true
            });
            StatusMessage = $"未配置在线安装通道；已打开 CLIProxyAPI 运行目录：{paths.CliProxyApiDirectory}";
        }
        catch (Exception ex) when (IsRuntimeProcessFailure(ex))
        {
            StatusMessage = $"未配置在线安装通道；请手动打开 CLIProxyAPI 运行目录：{paths.CliProxyApiDirectory}。{ex.Message}";
        }
    }

    public void MarkCopied(string label)
    {
        StatusMessage = $"已复制{label}。";
    }

    public async Task<string> ResolveClientKeyClipboardTextAsync(GatewayClientKeyViewModel key)
    {
        ArgumentNullException.ThrowIfNull(key);

        try
        {
            var clientKey = await LoadDefaultClientKeyAsync();
            if (clientKey is null)
            {
                clientKey = GenerateClientKey();
                await SaveDefaultClientKeyAsync(clientKey);
                LoadClientKeys();
                LoadAccounts();
                ReloadOverviewStats();
                StatusMessage = $"已生成并复制 CPA 默认客户端密钥；凭据已保存到 Windows 受保护存储。";
                return clientKey;
            }

            StatusMessage = $"已复制{key.Label}。";
            return clientKey;
        }
        catch (Exception ex) when (IsCredentialStoreFailure(ex))
        {
            StatusMessage = $"未复制占位符；CPA 默认客户端密钥读取失败，已复制配置说明。{ex.Message}";
            return BuildClientKeyConfigurationText();
        }
    }

    public string BuildDiagnosticsSummary()
    {
        var command = BuildRuntimeCommand();
        return string.Join(Environment.NewLine, new[]
        {
            "AIUsage Windows CPA 网关",
            $"运行状态：{RuntimeStateText}",
            $"接口地址：{RuntimeEndpoint}",
            $"运行文件：{command.FileName}",
            $"账号：{AccountSummaryText}",
            $"接入：{ConnectionSummaryText}",
            $"模型：{ModelCatalogSummary}",
            $"运行目录：{paths.CliProxyApiDirectory}",
            $"日志目录：{paths.LogsDirectory}",
            $"用量归档：{paths.UsageArchiveDirectory}"
        });
    }

    private void ReloadWindowsState()
    {
        VersionText = DetectInstalledVersionText();
        LatestVersionText = VersionText;
        LoadModelCatalog();
        LoadAccounts();
        LoadConnectableAccounts();
        LoadManagedApps();
        LoadEndpoints();
        LoadClientKeys();
        LoadInstalledVersions();
        LoadRecentLogs();
        LastModelRefreshText = $"扫描于 {DateTimeOffset.Now:HH:mm}";
        LastAccountRefreshText = $"扫描于 {DateTimeOffset.Now:HH:mm}";
        RefreshFilteredModels();
        ReloadOverviewStats();
        NotifyConnectionProperties();
    }

    private void ReloadOverviewStats()
    {
        var gatewayStatus = scanner.Scan(AppSectionId.CpaGateway);
        var existingPathCount = gatewayStatus.PathChecks.Count(check => check.Exists);

        OverviewStats.Clear();
        OverviewStats.Add(new GatewayStatViewModel("本机路径", $"{existingPathCount}/{gatewayStatus.PathChecks.Count}", "运行目录、日志和凭据", "\uE838"));
        OverviewStats.Add(new GatewayStatViewModel("模型来源", allModels.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "来自本机目录或注册表", "\uE8B3"));
        OverviewStats.Add(new GatewayStatViewModel("托管应用", $"{ManagedApps.Count(app => app.IsConnected)}/{ManagedApps.Count}", "按配置文件检测", "\uE8A7"));
        OverviewStats.Add(new GatewayStatViewModel("版本", VersionText, "CLIProxyAPI 本机状态", "\uE930"));

        OnPropertyChanged(nameof(AccountSummaryText));
        OnPropertyChanged(nameof(ConnectionSummaryText));
    }

    private void LoadModelCatalog()
    {
        allModels.Clear();

        var catalogFiles = EnumerateExistingFiles(paths.CliProxyApiDirectory, "*.json")
            .Where(file => FileNameContains(file, "model") || FileNameContains(file, "catalog") || FileNameContains(file, "provider"))
            .Take(12)
            .ToArray();

        foreach (var file in catalogFiles)
        {
            allModels.Add(new GatewayModelViewModel(
                "CLIProxyAPI",
                Path.GetFileNameWithoutExtension(file),
                file,
                "从本机模型目录发现"));
        }

        if (allModels.Count > 0)
        {
            return;
        }

        foreach (var provider in providerRegistry.Providers.Where(provider => provider.Kind == ProviderKind.Link))
        {
            allModels.Add(new GatewayModelViewModel(
                provider.DisplayName,
                "等待 CPA 模型发现",
                provider.Id,
                provider.Description));
        }
    }

    private void LoadAccounts()
    {
        Accounts.Clear();

        AddAccountIfExists("AIUsage", "AIUsage 凭据文件", paths.CredentialsFile, "Windows 受保护凭据", "本机凭据");
        AddAccountIfExists("Codex", "Codex 登录文件", Path.Combine(paths.CodexDirectory, "auth.json"), "可同步到 CPA", "订阅账号");
        AddAccountIfExists("Claude", "Claude 配置目录", paths.ClaudeDirectory, "可同步到 Claude 托管接入", "配置目录");
        AddAccountIfExists("OpenCode", "OpenCode 配置目录", paths.OpenCodeConfigDirectory, "可同步到 OpenCode 托管接入", "配置目录");

        if (Accounts.Count == 0)
        {
            Accounts.Add(new GatewayAccountViewModel(
                "本机",
                "未检测到可导入账号",
                $"账号资料目录：{paths.ProfilesDirectory}",
                "待连接",
                "0 个来源",
                "等待导入",
                paths.ProfilesDirectory));
        }

        OnPropertyChanged(nameof(AccountSummaryText));
    }

    private void AddAccountIfExists(
        string providerName,
        string label,
        string sourcePath,
        string detail,
        string modelCountText)
    {
        var exists = File.Exists(sourcePath) || Directory.Exists(sourcePath);
        if (!exists)
        {
            return;
        }

        Accounts.Add(new GatewayAccountViewModel(
            providerName,
            label,
            $"{detail} · {sourcePath}",
            "已发现",
            modelCountText,
            "刚刚扫描",
            sourcePath));
    }

    private void LoadConnectableAccounts()
    {
        ConnectableAccounts.Clear();

        AddCandidateIfExists("Codex", "Codex 订阅账号", Path.Combine(paths.CodexDirectory, "auth.json"), "从 %USERPROFILE%\\.codex\\auth.json 同步到 CPA 账号池");
        AddCandidateIfExists("Claude", "Claude Code 配置", paths.ClaudeDirectory, "保留原凭据，只创建 CPA 托管连接");
        AddCandidateIfExists("OpenCode", "OpenCode 配置", paths.OpenCodeConfigDirectory, "从 OpenCode 配置目录创建 CPA provider 入口");

        OnPropertyChanged(nameof(AccountSummaryText));
    }

    private void AddCandidateIfExists(string providerName, string label, string sourcePath, string detail)
    {
        if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
        {
            return;
        }

        ConnectableAccounts.Add(new GatewayCandidateAccountViewModel(providerName, label, $"{detail} · {sourcePath}", sourcePath));
    }

    private void LoadManagedApps()
    {
        foreach (var app in ManagedApps)
        {
            app.PropertyChanged -= ManagedApp_PropertyChanged;
        }

        ManagedApps.Clear();

        AddManagedApp("Codex", "Responses API", Path.Combine(paths.CodexDirectory, "config.toml"), ProxyTarget.Codex, "\uE943");
        AddManagedApp("Claude Code", "Anthropic Messages", Path.Combine(paths.ClaudeDirectory, "settings.json"), ProxyTarget.Claude, "\uE753");
        AddManagedApp("OpenCode", "OpenAI-compatible", Path.Combine(paths.OpenCodeConfigDirectory, "opencode.json"), ProxyTarget.OpenCode, "\uE774");
        AddManagedApp("CPA 本机 API", "Loopback", paths.CliProxyApiDirectory, ProxyTarget.Codex, "\uE7C3");

        foreach (var app in ManagedApps)
        {
            app.PropertyChanged += ManagedApp_PropertyChanged;
        }
    }

    private void AddManagedApp(string title, string protocolText, string sourcePath, ProxyTarget target, string glyph)
    {
        var command = BuildRuntimeCommand(target);
        var exists = File.Exists(sourcePath) || Directory.Exists(sourcePath);
        ManagedApps.Add(new GatewayManagedAppViewModel(
            title,
            protocolText,
            exists ? $"检测到配置：{sourcePath}" : $"等待配置：{sourcePath}",
            glyph,
            exists,
            exists,
            command.FileName));
    }

    private void LoadEndpoints()
    {
        Endpoints.Clear();
        Endpoints.Add(new GatewayEndpointViewModel("OpenAI Responses", "POST", "/v1/responses", "Codex 与 Responses 客户端", "Authorization: Bearer <client-key>"));
        Endpoints.Add(new GatewayEndpointViewModel("OpenAI Chat", "POST", "/v1/chat/completions", "OpenAI 兼容聊天客户端", "Authorization: Bearer <client-key>"));
        Endpoints.Add(new GatewayEndpointViewModel("Anthropic Messages", "POST", "/v1/messages", "Claude Code 与 Anthropic SDK", "X-Api-Key: <client-key>"));
        Endpoints.Add(new GatewayEndpointViewModel("Gemini Generate", "POST", "/v1beta/models/{model}:generateContent", "Google GenAI / Gemini REST", "X-Goog-Api-Key: <client-key>"));
        Endpoints.Add(new GatewayEndpointViewModel("Codex WebSocket", "GET", "/backend-api/codex/responses", "Codex Responses WebSocket 别名", "Authorization: Bearer <client-key>"));

        foreach (var endpoint in Endpoints)
        {
            endpoint.Origin = RuntimeEndpoint;
        }
    }

    private void LoadClientKeys()
    {
        ClientKeys.Clear();

        try
        {
            var credential = LoadDefaultClientCredential();
            if (credential is not null)
            {
                ClientKeys.Add(new GatewayClientKeyViewModel(
                    "默认客户端密钥",
                    MaskClientKey(Encoding.UTF8.GetString(credential.Secret)),
                    "Windows 受保护凭据 · Bearer / X-Api-Key / X-Goog-Api-Key",
                    DefaultClientCredentialId,
                    canCopySecret: true));
                return;
            }
        }
        catch (Exception ex) when (IsCredentialStoreFailure(ex))
        {
            ClientKeys.Add(new GatewayClientKeyViewModel(
                "默认客户端密钥",
                $"无法读取受保护凭据：{paths.CredentialsFile}",
                "复制按钮会复制配置说明，不会复制占位符",
                DefaultClientCredentialId,
                canCopySecret: false));
            return;
        }

        ClientKeys.Add(new GatewayClientKeyViewModel(
            "默认客户端密钥",
            $"尚未生成；凭据将保存到：{paths.CredentialsFile}",
            "点击重新生成，或复制时自动生成本机密钥",
            DefaultClientCredentialId,
            canCopySecret: true));
    }

    private void LoadInstalledVersions()
    {
        InstalledVersions.Clear();

        var executables = EnumerateExistingFiles(paths.CliProxyApiDirectory, "*.exe")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(5)
            .ToArray();

        foreach (var executable in executables)
        {
            InstalledVersions.Add(new GatewayInstalledVersionViewModel(
                Path.GetFileNameWithoutExtension(executable),
                executable == DetectGatewayExecutablePath() ? "当前" : "可选择",
                File.GetLastWriteTime(executable).ToString("yyyy-MM-dd HH:mm")));
        }

        if (InstalledVersions.Count == 0)
        {
            InstalledVersions.Add(new GatewayInstalledVersionViewModel(
                "未安装",
                "等待放入 CLIProxyAPI",
                paths.CliProxyApiDirectory));
        }
    }

    private void LoadRecentLogs()
    {
        RecentLogs.Clear();

        var logFiles = EnumerateExistingFiles(paths.LogsDirectory, "*.log")
            .Concat(EnumerateExistingFiles(paths.CliProxyApiDirectory, "*.log"))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(3)
            .ToArray();

        foreach (var file in logFiles)
        {
            foreach (var line in ReadLastNonEmptyLines(file, 2))
            {
                RecentLogs.Add(new GatewayLogLineViewModel(
                    File.GetLastWriteTime(file).ToString("HH:mm:ss"),
                    Path.GetFileName(file),
                    line));
            }
        }

        if (RecentLogs.Count == 0)
        {
            RecentLogs.Add(new GatewayLogLineViewModel(
                DateTimeOffset.Now.ToString("HH:mm:ss"),
                "本机状态",
                $"未发现 CPA 日志；日志目录：{paths.LogsDirectory}"));
        }
    }

    private void RefreshFilteredModels()
    {
        var query = ModelQuery.Trim();
        var models = allModels
            .Where(model => string.IsNullOrWhiteSpace(query) || model.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(model => model.ProviderName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(model => model.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        FilteredModels.Clear();
        foreach (var model in models)
        {
            FilteredModels.Add(model);
        }

        OnPropertyChanged(nameof(ModelCatalogSummary));
    }

    private StoredCredential? LoadDefaultClientCredential()
    {
        var store = new DpapiCredentialStore(paths.CredentialsFile);
        return store.LoadAsync()
            .GetAwaiter()
            .GetResult()
            .FirstOrDefault(IsDefaultClientCredential);
    }

    private async Task<string?> LoadDefaultClientKeyAsync()
    {
        var store = new DpapiCredentialStore(paths.CredentialsFile);
        var credentials = await store.LoadAsync();
        var credential = credentials.FirstOrDefault(IsDefaultClientCredential);
        return credential is null
            ? null
            : Encoding.UTF8.GetString(credential.Secret);
    }

    private async Task SaveDefaultClientKeyAsync(string clientKey)
    {
        var store = new DpapiCredentialStore(paths.CredentialsFile);
        var credentials = (await store.LoadAsync())
            .Where(credential => !IsDefaultClientCredential(credential))
            .ToList();
        var now = DateTimeOffset.UtcNow;

        credentials.Add(new StoredCredential(
            DefaultClientCredentialId,
            CpaGatewayProviderId,
            DefaultClientAccountLabel,
            Encoding.UTF8.GetBytes(clientKey))
        {
            SecretKind = "api-key",
            DisplayName = "CPA 默认客户端密钥",
            CreatedAt = now,
            Metadata = new Dictionary<string, string>
            {
                ["origin"] = "AIUsage.Windows.CpaGateway",
                ["credentialRole"] = "client-key"
            }
        });

        await store.SaveAsync(credentials);
    }

    private static bool IsDefaultClientCredential(StoredCredential credential) =>
        string.Equals(credential.Id, DefaultClientCredentialId, StringComparison.Ordinal);

    private static string GenerateClientKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return "cpa-" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string MaskClientKey(string clientKey)
    {
        if (clientKey.Length <= 14)
        {
            return "已保存（隐藏）";
        }

        return $"{clientKey[..8]}...{clientKey[^6..]}";
    }

    private string BuildClientKeyConfigurationText() =>
        string.Join(Environment.NewLine, new[]
        {
            "CPA Gateway 客户端密钥当前不可读取。",
            $"凭据文件：{paths.CredentialsFile}",
            $"运行目录：{paths.CliProxyApiDirectory}",
            "请在 AIUsage Windows 的 CPA 网关 > 密钥 页面点击“重新生成默认密钥”，或确认当前 Windows 用户可访问 DPAPI 凭据。"
        });

    private static bool IsCredentialStoreFailure(Exception ex) =>
        ex is IOException
            or UnauthorizedAccessException
            or CryptographicException
            or InvalidOperationException
            or FormatException
            or JsonException;

    private static bool IsRuntimeProcessFailure(Exception ex) =>
        ex is Win32Exception
            or InvalidOperationException
            or IOException
            or UnauthorizedAccessException;

    private RuntimeCommand BuildRuntimeCommand(ProxyTarget target = ProxyTarget.Codex)
    {
        var executable = DetectGatewayExecutablePath()
            ?? Path.Combine(paths.CliProxyApiDirectory, "quota-server.exe");
        return RuntimeCommandBuilder.ForQuotaServer(
            executable,
            target,
            (int)RuntimePort,
            RuntimeEndpoint,
            AllowLanAccess);
    }

    private bool HasGatewayExecutable() => DetectGatewayExecutablePath() is not null;

    private string? DetectGatewayExecutablePath() =>
        EnumerateExistingFiles(paths.CliProxyApiDirectory, "*.exe")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();

    private string DetectInstalledVersionText()
    {
        var executable = DetectGatewayExecutablePath();
        if (executable is null)
        {
            return "未安装";
        }

        var modified = File.GetLastWriteTime(executable);
        return $"{Path.GetFileNameWithoutExtension(executable)} · {modified:yyyy-MM-dd}";
    }

    private static IEnumerable<string> EnumerateExistingFiles(string directory, string pattern)
    {
        if (!Directory.Exists(directory))
        {
            return Array.Empty<string>();
        }

        try
        {
            return Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories).ToArray();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    private static IReadOnlyList<string> ReadLastNonEmptyLines(string file, int count)
    {
        try
        {
            return File.ReadLines(file)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(count)
                .ToArray();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static bool FileNameContains(string file, string value) =>
        Path.GetFileName(file).Contains(value, StringComparison.OrdinalIgnoreCase);

    private void ManagedApp_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GatewayManagedAppViewModel.IsSelected) or nameof(GatewayManagedAppViewModel.IsConnected))
        {
            NotifyConnectionProperties();
        }
    }

    private void NotifyConnectionProperties()
    {
        OnPropertyChanged(nameof(ConnectionSummaryText));
        OnPropertyChanged(nameof(HasConnectionChanges));
    }
}

public sealed record GatewayStatViewModel(string Label, string Value, string Detail, string Glyph);

public sealed record GatewayModelViewModel(string ProviderName, string DisplayName, string ModelId, string ProtocolText)
{
    public string SearchText => $"{ProviderName} {DisplayName} {ModelId} {ProtocolText}";
}

public sealed class GatewayAccountViewModel : ObservableObject
{
    private bool isEnabledInPool = true;
    private string statusText;
    private string lastCheckedText;

    public GatewayAccountViewModel(
        string providerName,
        string label,
        string detail,
        string statusText,
        string modelCountText,
        string lastCheckedText,
        string sourcePath)
    {
        ProviderName = providerName;
        Label = label;
        Detail = detail;
        this.statusText = statusText;
        ModelCountText = modelCountText;
        this.lastCheckedText = lastCheckedText;
        SourcePath = sourcePath;
    }

    public string ProviderName { get; }

    public string Label { get; }

    public string Detail { get; }

    public string ModelCountText { get; }

    public string SourcePath { get; }

    public bool IsEnabledInPool
    {
        get => isEnabledInPool;
        set => SetProperty(ref isEnabledInPool, value);
    }

    public string StatusText
    {
        get => statusText;
        set => SetProperty(ref statusText, value);
    }

    public string LastCheckedText
    {
        get => lastCheckedText;
        set => SetProperty(ref lastCheckedText, value);
    }
}

public sealed record GatewayCandidateAccountViewModel(string ProviderName, string Label, string Detail, string SourcePath);

public sealed class GatewayManagedAppViewModel : ObservableObject
{
    private bool isSelected;
    private bool isConnected;

    public GatewayManagedAppViewModel(
        string title,
        string protocolText,
        string detail,
        string glyph,
        bool isSelected,
        bool isConnected,
        string runtimeFile)
    {
        Title = title;
        ProtocolText = protocolText;
        Detail = detail;
        Glyph = glyph;
        this.isSelected = isSelected;
        this.isConnected = isConnected;
        RuntimeFile = runtimeFile;
    }

    public string Title { get; }

    public string ProtocolText { get; }

    public string Detail { get; }

    public string Glyph { get; }

    public string RuntimeFile { get; }

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (SetProperty(ref isSelected, value))
            {
                OnPropertyChanged(nameof(ConnectionStateText));
            }
        }
    }

    public bool IsConnected
    {
        get => isConnected;
        set
        {
            if (SetProperty(ref isConnected, value))
            {
                OnPropertyChanged(nameof(ConnectionStateText));
            }
        }
    }

    public string ConnectionStateText
    {
        get
        {
            if (IsSelected == IsConnected)
            {
                return IsConnected ? "已连接" : "未连接";
            }

            return IsSelected ? "将连接" : "将移除";
        }
    }
}

public sealed class GatewayEndpointViewModel : ObservableObject
{
    private string origin = "http://127.0.0.1:17860";

    public GatewayEndpointViewModel(
        string title,
        string method,
        string routePath,
        string detail,
        string authText)
    {
        Title = title;
        Method = method;
        RoutePath = routePath;
        Detail = detail;
        AuthText = authText;
    }

    public string Title { get; }

    public string Method { get; }

    public string RoutePath { get; }

    public string Detail { get; }

    public string AuthText { get; }

    public string Origin
    {
        get => origin;
        set
        {
            if (SetProperty(ref origin, value))
            {
                OnPropertyChanged(nameof(BaseUrl));
                OnPropertyChanged(nameof(FullEndpoint));
            }
        }
    }

    public string BaseUrl => Origin + (RoutePath.StartsWith("/v1beta", StringComparison.OrdinalIgnoreCase) ? "/v1beta" : "/v1");

    public string FullEndpoint => Origin + RoutePath;
}

public sealed class GatewayClientKeyViewModel : ObservableObject
{
    private string maskedValue;

    public GatewayClientKeyViewModel(
        string label,
        string maskedValue,
        string scopeText,
        string credentialId = "",
        bool canCopySecret = false)
    {
        Label = label;
        this.maskedValue = maskedValue;
        ScopeText = scopeText;
        CredentialId = credentialId;
        CanCopySecret = canCopySecret;
    }

    public string Label { get; }

    public string CredentialId { get; }

    public bool CanCopySecret { get; }

    public string MaskedValue
    {
        get => maskedValue;
        set => SetProperty(ref maskedValue, value);
    }

    public string ScopeText { get; }
}

public sealed record GatewayInstalledVersionViewModel(string Version, string StateText, string InstalledAtText);

public sealed record GatewayLogLineViewModel(string TimeText, string Category, string Message);
