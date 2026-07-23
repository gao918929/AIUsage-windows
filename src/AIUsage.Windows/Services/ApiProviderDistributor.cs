using System.Text.Json;
using System.Text.Json.Serialization;
using AIUsage.Core.Services;

namespace AIUsage.Windows.Services;

public sealed record ApiProviderDistributionResult(
    bool Succeeded,
    string Message,
    IReadOnlyList<string> AppliedTargets)
{
    public static ApiProviderDistributionResult Success(string message, IEnumerable<string> targets) =>
        new(true, message, targets.ToArray());

    public static ApiProviderDistributionResult Failure(string message, IEnumerable<string> targets) =>
        new(false, message, targets.ToArray());
}

public sealed class ApiProviderDistributor
{
    private const string CodexNodeStoreFileName = "aiusage-codex-nodes.json";
    private const string ClaudeNodeStoreFileName = "aiusage-claude-nodes.json";
    private const string OpenCodeNodeStoreFileName = "aiusage-opencode-nodes.json";

    private const string OpenAICompatibleProtocol = "OpenAI 兼容";
    private const string AnthropicProtocol = "Anthropic";
    private const string ResponsesProtocol = "Responses";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly WindowsAppPaths paths;
    private readonly int cpaPort;
    private readonly ApiProviderCpaLinkStore cpaLinks;

    public ApiProviderDistributor(WindowsAppPaths paths, int cpaPort = ApiProviderCpaLoopGuard.DefaultCpaPort)
    {
        this.paths = paths;
        this.cpaPort = cpaPort;
        cpaLinks = new ApiProviderCpaLinkStore(paths);
    }

    public IReadOnlySet<string> CurrentTargets(string providerId)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (CodexStore.Load(CodexStorePath).Nodes.Any(node => IsLinked(node.LinkedProviderId, providerId)))
        {
            targets.Add(ApiProviderDistributionTargets.Codex);
        }

        if (ClaudeStore.Load(ClaudeStorePath).Nodes.Any(node => IsLinked(node.LinkedProviderId, providerId)))
        {
            targets.Add(ApiProviderDistributionTargets.Claude);
        }

        if (OpenCodeStore.Load(OpenCodeStorePath).Nodes.Any(node => IsLinked(node.LinkedProviderId, providerId)))
        {
            targets.Add(ApiProviderDistributionTargets.OpenCode);
        }

        if (cpaLinks.HasLink(providerId))
        {
            targets.Add(ApiProviderDistributionTargets.Cpa);
        }

        return targets;
    }

    public ApiProviderDistributionResult SyncFromMaster(ApiProviderRecord provider) =>
        SetDistribution(provider, CurrentTargets(provider.Id));

    public ApiProviderDistributionResult SetDistribution(ApiProviderRecord provider, IEnumerable<string> targets)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(targets);

        var requestedTargets = targets
            .Select(ApiProviderDistributionTargets.Normalize)
            .Where(target => !string.IsNullOrWhiteSpace(target))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var appliedTargets = new List<string>();
        var errors = new List<string>();

        foreach (var target in ApiProviderDistributionTargets.All)
        {
            var wantsTarget = requestedTargets.Contains(target)
                && ApiProviderDistributionTargets.Supports(target, provider.ApiFormat);

            if (target == ApiProviderDistributionTargets.Cpa)
            {
                if (wantsTarget)
                {
                    if (ApiProviderCpaLoopGuard.BlockReason(provider, cpaPort) is { } reason)
                    {
                        cpaLinks.RemoveLink(provider.Id);
                        errors.Add(reason);
                    }
                    else
                    {
                        cpaLinks.RemoveLink(provider.Id);
                        errors.Add("Windows 版尚未接入 CPA 管理 API，未创建 CPA 上游；请在 CPA 网关页面手动添加该上游。");
                    }
                }
                else
                {
                    cpaLinks.RemoveLink(provider.Id);
                }

                continue;
            }

            if (wantsTarget)
            {
                UpsertLocalChild(provider, target);
                appliedTargets.Add(target);
            }
            else
            {
                RemoveLocalChild(provider.Id, target);
            }
        }

        var message = BuildResultMessage(appliedTargets, errors);
        return errors.Count == 0
            ? ApiProviderDistributionResult.Success(message, appliedTargets)
            : ApiProviderDistributionResult.Failure(message, appliedTargets);
    }

    public void HandleProviderDeletion(string providerId)
    {
        RemoveLocalChild(providerId, ApiProviderDistributionTargets.Codex);
        RemoveLocalChild(providerId, ApiProviderDistributionTargets.Claude);
        RemoveLocalChild(providerId, ApiProviderDistributionTargets.OpenCode);
        cpaLinks.RemoveLink(providerId);
    }

    private string CodexStorePath => Path.Combine(paths.SettingsDirectory, CodexNodeStoreFileName);
    private string ClaudeStorePath => Path.Combine(paths.SettingsDirectory, ClaudeNodeStoreFileName);
    private string OpenCodeStorePath => Path.Combine(paths.SettingsDirectory, OpenCodeNodeStoreFileName);

    private void UpsertLocalChild(ApiProviderRecord provider, string target)
    {
        switch (target)
        {
            case ApiProviderDistributionTargets.Codex:
                UpsertCodexChild(provider);
                break;
            case ApiProviderDistributionTargets.Claude:
                UpsertClaudeChild(provider);
                break;
            case ApiProviderDistributionTargets.OpenCode:
                UpsertOpenCodeChild(provider);
                break;
        }
    }

    private void RemoveLocalChild(string providerId, string target)
    {
        switch (target)
        {
            case ApiProviderDistributionTargets.Codex:
                var codex = CodexStore.Load(CodexStorePath);
                if (codex.Nodes.RemoveAll(node => IsLinked(node.LinkedProviderId, providerId)) > 0)
                {
                    codex.Save(CodexStorePath);
                }

                break;
            case ApiProviderDistributionTargets.Claude:
                var claude = ClaudeStore.Load(ClaudeStorePath);
                if (claude.Nodes.RemoveAll(node => IsLinked(node.LinkedProviderId, providerId)) > 0)
                {
                    claude.Save(ClaudeStorePath);
                }

                break;
            case ApiProviderDistributionTargets.OpenCode:
                var openCode = OpenCodeStore.Load(OpenCodeStorePath);
                if (openCode.Nodes.RemoveAll(node => IsLinked(node.LinkedProviderId, providerId)) > 0)
                {
                    openCode.Save(OpenCodeStorePath);
                }

                break;
        }
    }

    private void UpsertCodexChild(ApiProviderRecord provider)
    {
        var store = CodexStore.Load(CodexStorePath);
        var index = store.Nodes.FindIndex(node => IsLinked(node.LinkedProviderId, provider.Id));
        var existing = index >= 0 ? store.Nodes[index] : null;
        var next = existing?.Clone() ?? new CodexNodeRecord
        {
            Id = LinkNodeId(provider.Id, ApiProviderDistributionTargets.Codex),
            ProxyPort = NextAvailablePort(store.Nodes.Select(node => node.ProxyPort), 15741),
            Accent = "brand",
            HealthText = "未测试"
        };

        ApplySharedFields(next, provider, "Responses · 链接节点", "由 API 提供商分发的 Codex 链接节点。");
        next.LinkedProviderId = provider.Id;

        if (index >= 0)
        {
            store.Nodes[index] = next;
        }
        else
        {
            store.Nodes.Insert(0, next);
        }

        store.Save(CodexStorePath);
    }

    private void UpsertClaudeChild(ApiProviderRecord provider)
    {
        var store = ClaudeStore.Load(ClaudeStorePath);
        var index = store.Nodes.FindIndex(node => IsLinked(node.LinkedProviderId, provider.Id));
        var existing = index >= 0 ? store.Nodes[index] : null;
        var next = existing?.Clone() ?? new ClaudeNodeRecord
        {
            Id = LinkNodeId(provider.Id, ApiProviderDistributionTargets.Claude),
            AccentKey = AccentFor(provider.ApiFormat),
            TestSummary = "未测试",
            TestState = "untested"
        };

        if (SharedFieldWins(next.OverriddenKeys, "name"))
        {
            next.Name = DisplayNameFor(provider);
        }

        if (SharedFieldWins(next.OverriddenKeys, "baseURL"))
        {
            next.Endpoint = provider.BaseUrl.Trim();
        }

        if (SharedFieldWins(next.OverriddenKeys, "models"))
        {
            next.ModelTags = ModelNames(provider);
        }

        if (SharedFieldWins(next.OverriddenKeys, "defaultModel") && !string.IsNullOrWhiteSpace(EffectiveDefaultModel(provider)))
        {
            next.DefaultModel = EffectiveDefaultModel(provider);
            next.ModelTags = MoveDefaultModelFirst(next.ModelTags, next.DefaultModel);
        }

        next.ProtocolBadge = ProtocolBadgeFor(provider.ApiFormat);
        next.Description = DescriptionFor(provider, "Claude");
        next.LinkedProviderId = provider.Id;

        if (index >= 0)
        {
            store.Nodes[index] = next;
        }
        else
        {
            store.Nodes.Insert(0, next);
        }

        store.Save(ClaudeStorePath);
    }

    private void UpsertOpenCodeChild(ApiProviderRecord provider)
    {
        var store = OpenCodeStore.Load(OpenCodeStorePath);
        var index = store.Nodes.FindIndex(node => IsLinked(node.LinkedProviderId, provider.Id));
        var existing = index >= 0 ? store.Nodes[index] : null;
        var protocol = ProtocolOptionFor(provider.ApiFormat);
        var next = existing?.Clone() ?? new OpenCodeNodeRecord
        {
            Id = LinkNodeId(provider.Id, ApiProviderDistributionTargets.OpenCode),
            ManagedProviderId = $"aiusage-api-{SafeIdentifier(provider.Id)}",
            ProxyPort = NextAvailablePort(store.Nodes.Select(node => node.ProxyPort), 14401),
            Accent = AccentFor(provider.ApiFormat)
        };

        if (SharedFieldWins(next.OverriddenKeys, "name"))
        {
            next.Name = DisplayNameFor(provider);
        }

        if (SharedFieldWins(next.OverriddenKeys, "baseURL"))
        {
            next.BaseUrl = provider.BaseUrl.Trim();
        }

        if (SharedFieldWins(next.OverriddenKeys, "models"))
        {
            next.Models = ModelNames(provider);
        }

        if (SharedFieldWins(next.OverriddenKeys, "defaultModel"))
        {
            next.DefaultModel = EffectiveDefaultModel(provider);
            next.Models = MoveDefaultModelFirst(next.Models, next.DefaultModel);
        }

        next.ProtocolOption = protocol;
        next.ProtocolBadge = ProtocolBadgeFor(provider.ApiFormat);
        next.Description = DescriptionFor(provider, "OpenCode");
        next.LastSyncText = $"API 提供商 · {DateTime.Now:MM-dd HH:mm}";
        next.LinkedProviderId = provider.Id;

        if (index >= 0)
        {
            store.Nodes[index] = next;
        }
        else
        {
            store.Nodes.Insert(0, next);
        }

        store.Save(OpenCodeStorePath);
    }

    private static void ApplySharedFields(CodexNodeRecord node, ApiProviderRecord provider, string badge, string fallbackDescription)
    {
        if (SharedFieldWins(node.OverriddenKeys, "name"))
        {
            node.Name = DisplayNameFor(provider);
        }

        if (SharedFieldWins(node.OverriddenKeys, "baseURL"))
        {
            node.BaseUrl = provider.BaseUrl.Trim();
        }

        if (SharedFieldWins(node.OverriddenKeys, "models"))
        {
            node.Models = ModelNames(provider);
        }

        if (SharedFieldWins(node.OverriddenKeys, "defaultModel"))
        {
            node.DefaultModel = EffectiveDefaultModel(provider);
            node.Models = MoveDefaultModelFirst(node.Models, node.DefaultModel);
        }

        node.ProviderBadge = badge;
        node.Description = DescriptionFor(provider, "Codex", fallbackDescription);
    }

    private static string BuildResultMessage(IReadOnlyCollection<string> appliedTargets, IReadOnlyCollection<string> errors)
    {
        var appliedText = appliedTargets.Count == 0
            ? "未勾选可自动分发目标"
            : $"已分发到 {string.Join("、", appliedTargets.Select(ApiProviderDistributionTargets.DisplayName))}";

        if (errors.Count == 0)
        {
            return appliedTargets.Count == 0
                ? "已保存提供商；未勾选分发目标。"
                : $"{appliedText}。";
        }

        return $"{appliedText}；{string.Join("；", errors)}";
    }

    private static bool IsLinked(string? value, string providerId) =>
        !string.IsNullOrWhiteSpace(providerId) &&
        string.Equals(value?.Trim(), providerId.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SharedFieldWins(IEnumerable<string>? overriddenKeys, string key) =>
        overriddenKeys is null || !overriddenKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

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

    private static string DescriptionFor(ApiProviderRecord provider, string target, string? fallback = null) =>
        string.IsNullOrWhiteSpace(provider.Name)
            ? fallback ?? $"由 API 提供商分发的 {target} 链接节点。"
            : $"由 API 提供商「{provider.Name.Trim()}」分发的 {target} 链接节点。";

    private static List<string> ModelNames(ApiProviderRecord provider)
    {
        var models = provider.Models
            .Where(model => !string.IsNullOrWhiteSpace(model.Name))
            .Select(model => model.Name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var defaultModel = EffectiveDefaultModel(provider);
        if (models.Count == 0 && !string.IsNullOrWhiteSpace(defaultModel))
        {
            models.Add(defaultModel);
        }

        return MoveDefaultModelFirst(models, defaultModel);
    }

    private static string EffectiveDefaultModel(ApiProviderRecord provider)
    {
        var modelNames = provider.Models
            .Where(model => !string.IsNullOrWhiteSpace(model.Name))
            .Select(model => model.Name.Trim())
            .ToList();
        var defaultModel = provider.DefaultModel.Trim();
        return modelNames.Contains(defaultModel, StringComparer.OrdinalIgnoreCase)
            ? defaultModel
            : modelNames.FirstOrDefault() ?? defaultModel;
    }

    private static List<string> MoveDefaultModelFirst(IEnumerable<string> models, string defaultModel)
    {
        var result = models
            .Where(model => !string.IsNullOrWhiteSpace(model))
            .Select(model => model.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (string.IsNullOrWhiteSpace(defaultModel))
        {
            return result;
        }

        result.RemoveAll(model => string.Equals(model, defaultModel, StringComparison.OrdinalIgnoreCase));
        result.Insert(0, defaultModel.Trim());
        return result;
    }

    private static string ProtocolOptionFor(string format) =>
        ApiProviderFormats.Normalize(format) switch
        {
            ApiProviderFormats.Anthropic => AnthropicProtocol,
            ApiProviderFormats.OpenAIResponses => ResponsesProtocol,
            _ => OpenAICompatibleProtocol
        };

    private static string ProtocolBadgeFor(string format) =>
        ApiProviderFormats.Normalize(format) switch
        {
            ApiProviderFormats.Anthropic => "Anthropic · 链接节点",
            ApiProviderFormats.OpenAIResponses => "Responses · 链接节点",
            _ => "OpenAI 兼容 · 链接节点"
        };

    private static string AccentFor(string format) =>
        ApiProviderFormats.Normalize(format) switch
        {
            ApiProviderFormats.Anthropic => "orange",
            ApiProviderFormats.OpenAIResponses => "purple",
            _ => "brand"
        };

    private static int NextAvailablePort(IEnumerable<int> usedPorts, int preferred)
    {
        var used = usedPorts.Where(port => port is >= 1024 and <= 65535).ToHashSet();
        var port = Math.Clamp(preferred, 1024, 65535);
        while (used.Contains(port) && port < 65535)
        {
            port++;
        }

        return port;
    }

    private static string LinkNodeId(string providerId, string target) =>
        $"api-provider-{SafeIdentifier(providerId)}-{ApiProviderDistributionTargets.Normalize(target).ToLowerInvariant()}";

    private static string SafeIdentifier(string value)
    {
        var chars = value.Trim()
            .Select(character => char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-')
            .ToArray();
        var id = new string(chars).Trim('-');
        while (id.Contains("--", StringComparison.Ordinal))
        {
            id = id.Replace("--", "-", StringComparison.Ordinal);
        }

        return string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id;
    }

    private abstract class JsonStoreFile<TStore>
        where TStore : JsonStoreFile<TStore>, new()
    {
        public int Version { get; set; } = 1;

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public static TStore Load(string path)
        {
            if (!File.Exists(path))
            {
                return new TStore();
            }

            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<TStore>(json, JsonOptions) ?? new TStore();
            }
            catch
            {
                return new TStore();
            }
        }

        public void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize((TStore)this, JsonOptions)
                .ReplaceLineEndings(Environment.NewLine);
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, path, overwrite: true);
        }
    }

    private sealed class CodexStore : JsonStoreFile<CodexStore>
    {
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
        public string Accent { get; set; } = "brand";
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
        public string LinkedProviderId { get; set; } = string.Empty;
        public List<string>? OverriddenKeys { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public CodexNodeRecord Clone() => CopyThroughJson<CodexNodeRecord>(this);
    }

    private sealed class ClaudeStore : JsonStoreFile<ClaudeStore>
    {
        public string SelectedNodeId { get; set; } = string.Empty;
        public bool GlobalProxyEnabled { get; set; }
        public bool DesktopAttached { get; set; }
        public double DesktopPort { get; set; } = 15732;
        public string DesktopModelMode { get; set; } = "智能路由 · 来自选中节点模型/模板";
        public string LocalClientKey { get; set; } = string.Empty;
        public List<ClaudeNodeRecord> Nodes { get; set; } = new();
    }

    private sealed class ClaudeNodeRecord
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
        public string TestState { get; set; } = "untested";
        public string DefaultModel { get; set; } = string.Empty;
        public string LinkedProviderId { get; set; } = string.Empty;
        public List<string>? OverriddenKeys { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public ClaudeNodeRecord Clone() => CopyThroughJson<ClaudeNodeRecord>(this);
    }

    private sealed class OpenCodeStore : JsonStoreFile<OpenCodeStore>
    {
        public bool GlobalProxyEnabled { get; set; }
        public bool AllowLanBinding { get; set; }
        public double GlobalProxyPort { get; set; } = 14401;
        public string GlobalVirtualModel { get; set; } = "opencode/global-auto";
        public string LocalClientKey { get; set; } = string.Empty;
        public string SelectedProtocol { get; set; } = OpenAICompatibleProtocol;
        public string? SelectedNodeId { get; set; }
        public string? SelectedGlobalNodeId { get; set; }
        public int CustomNodeSerial { get; set; } = 1;
        public List<OpenCodeNodeRecord> Nodes { get; set; } = new();
    }

    private sealed class OpenCodeNodeRecord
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
        public string LinkedProviderId { get; set; } = string.Empty;
        public List<string>? OverriddenKeys { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public OpenCodeNodeRecord Clone() => CopyThroughJson<OpenCodeNodeRecord>(this);
    }

    private static T CopyThroughJson<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, JsonOptions);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidOperationException("无法复制 API Provider 链接节点。");
    }
}
