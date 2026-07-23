using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using AIUsage.Core.Models;
using AIUsage.Core.Services;

namespace AIUsage.Windows.Services;

public sealed class ApiProviderJsonStore
{
    public const string FileName = "aiusage-api-providers.json";

    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly DpapiCredentialStore? credentialStore;

    public ApiProviderJsonStore(WindowsAppPaths paths)
        : this(Path.Combine(paths.SettingsDirectory, FileName), paths.CredentialsFile)
    {
    }

    public ApiProviderJsonStore(string storePath)
        : this(storePath, credentialsFile: null)
    {
    }

    public ApiProviderJsonStore(string storePath, string? credentialsFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storePath);
        StorePath = storePath;
        credentialStore = string.IsNullOrWhiteSpace(credentialsFile)
            ? null
            : new DpapiCredentialStore(credentialsFile);
    }

    public string StorePath { get; }

    public IReadOnlyList<ApiProviderRecord> Load()
    {
        if (!File.Exists(StorePath))
        {
            return Array.Empty<ApiProviderRecord>();
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            var file = JsonSerializer.Deserialize<ApiProviderStoreFile>(json, JsonOptions);
            var credentials = LoadCredentialsById();
            return Sort(file?.Providers ?? new List<ApiProviderRecord>())
                .Select(Normalize)
                .Select(provider => AttachApiKey(provider, credentials))
                .ToList();
        }
        catch
        {
            return Array.Empty<ApiProviderRecord>();
        }
    }

    public ApiProviderRecord Upsert(ApiProviderRecord provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var providers = Load().Select(item => item.Clone()).ToList();
        var normalized = Normalize(provider);
        normalized.UpdatedAt = DateTimeOffset.Now;

        var index = providers.FindIndex(item => string.Equals(item.Id, normalized.Id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            normalized.CreatedAt = providers[index].CreatedAt;
            if (normalized.SortOrder == int.MaxValue)
            {
                normalized.SortOrder = providers[index].SortOrder;
            }

            providers[index] = normalized;
        }
        else
        {
            if (normalized.SortOrder == int.MaxValue)
            {
                var minOrder = providers.Count == 0 ? 0 : providers.Min(item => item.SortOrder);
                normalized.SortOrder = minOrder - 1;
            }

            providers.Insert(0, normalized);
        }

        Save(providers);
        return normalized.Clone();
    }

    public void Delete(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        var providers = Load()
            .Where(provider => !string.Equals(provider.Id, providerId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Save(providers);
    }

    public void Save(IEnumerable<ApiProviderRecord> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var normalized = Sort(providers.Select(Normalize)).ToList();
        foreach (var provider in normalized.Where(provider => string.IsNullOrWhiteSpace(provider.ApiKey)))
        {
            provider.CredentialId = string.Empty;
        }

        PersistCredentials(normalized);

        var directory = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var file = new ApiProviderStoreFile
        {
            Version = CurrentVersion,
            Providers = normalized.Select(provider =>
            {
                var sanitized = provider.Clone();
                sanitized.ApiKey = string.Empty;
                return sanitized;
            }).ToList()
        };

        var json = JsonSerializer.Serialize(file, JsonOptions);
        var temporaryPath = StorePath + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, StorePath, overwrite: true);
    }

    private static IEnumerable<ApiProviderRecord> Sort(IEnumerable<ApiProviderRecord> providers) =>
        providers.OrderBy(provider => provider.SortOrder)
            .ThenBy(provider => provider.CreatedAt);

    private static ApiProviderRecord Normalize(ApiProviderRecord provider)
    {
        var normalized = provider.Clone();
        normalized.Id = string.IsNullOrWhiteSpace(normalized.Id)
            ? CreateProviderId()
            : normalized.Id.Trim();
        normalized.Name = normalized.Name.Trim();
        normalized.BaseUrl = normalized.BaseUrl.Trim();
        normalized.ApiKey = (normalized.ApiKey ?? string.Empty).Trim();
        normalized.CredentialId = normalized.CredentialId.Trim();
        normalized.ApiFormat = ApiProviderFormats.Normalize(normalized.ApiFormat);
        if (!string.IsNullOrWhiteSpace(normalized.ApiKey) &&
            string.IsNullOrWhiteSpace(normalized.CredentialId))
        {
            normalized.CredentialId = CreateCredentialId(normalized.Id);
        }

        normalized.Models = normalized.Models
            .Where(model => !string.IsNullOrWhiteSpace(model.Name))
            .Select(model => model.Normalized())
            .ToList();
        normalized.DefaultModel = normalized.DefaultModel.Trim();
        if (string.IsNullOrWhiteSpace(normalized.DefaultModel) && normalized.Models.Count > 0)
        {
            normalized.DefaultModel = normalized.Models[0].Name;
        }

        normalized.DistributionTargets = normalized.DistributionTargets
            .Where(target => ApiProviderDistributionTargets.Supports(target, normalized.ApiFormat))
            .Select(ApiProviderDistributionTargets.Normalize)
            .Where(target => !string.IsNullOrWhiteSpace(target))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        normalized.CreatedAt = normalized.CreatedAt == default ? DateTimeOffset.Now : normalized.CreatedAt;
        normalized.UpdatedAt = normalized.UpdatedAt == default ? normalized.CreatedAt : normalized.UpdatedAt;
        return normalized;
    }

    private static string CreateProviderId() =>
        $"custom-api-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}";

    private static string CreateCredentialId(string providerId) =>
        $"api-provider-{providerId}";

    private Dictionary<string, StoredCredential> LoadCredentialsById()
    {
        if (credentialStore is null)
        {
            return new Dictionary<string, StoredCredential>(StringComparer.Ordinal);
        }

        try
        {
            return credentialStore.LoadAsync().GetAwaiter().GetResult()
                .Where(credential => string.Equals(credential.ProviderId, "api-provider", StringComparison.Ordinal))
                .ToDictionary(credential => credential.Id, StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, StoredCredential>(StringComparer.Ordinal);
        }
    }

    private static ApiProviderRecord AttachApiKey(
        ApiProviderRecord provider,
        IReadOnlyDictionary<string, StoredCredential> credentials)
    {
        var attached = provider.Clone();
        if (!string.IsNullOrWhiteSpace(attached.CredentialId) &&
            credentials.TryGetValue(attached.CredentialId, out var credential))
        {
            attached.ApiKey = Encoding.UTF8.GetString(credential.Secret);
        }

        return attached;
    }

    private void PersistCredentials(IReadOnlyCollection<ApiProviderRecord> providers)
    {
        if (credentialStore is null)
        {
            return;
        }

        var withSecrets = providers
            .Where(provider => !string.IsNullOrWhiteSpace(provider.ApiKey))
            .ToArray();

        var credentials = credentialStore.LoadAsync().GetAwaiter().GetResult()
            .Where(credential => !string.Equals(credential.ProviderId, "api-provider", StringComparison.Ordinal))
            .ToList();

        foreach (var provider in withSecrets)
        {
            credentials.Add(new StoredCredential(
                provider.CredentialId,
                "api-provider",
                provider.Id,
                Encoding.UTF8.GetBytes(provider.ApiKey))
            {
                SecretKind = "api-key",
                DisplayName = provider.Name,
                CreatedAt = provider.CreatedAt,
                LastUsedAt = DateTimeOffset.UtcNow,
                Metadata = new Dictionary<string, string>
                {
                    ["baseUrl"] = provider.BaseUrl,
                    ["format"] = provider.ApiFormat
                }
            });
        }

        credentialStore.SaveAsync(credentials).GetAwaiter().GetResult();
    }

    private sealed class ApiProviderStoreFile
    {
        public int Version { get; set; }
        public List<ApiProviderRecord> Providers { get; set; } = new();
    }
}

public sealed class ApiProviderRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("baseURL")]
    public string BaseUrl { get; set; } = string.Empty;

    public string CredentialId { get; set; } = string.Empty;

    [JsonIgnore]
    public string ApiKey { get; set; } = "";

    [JsonPropertyName("format")]
    public string ApiFormat { get; set; } = ApiProviderFormats.OpenAIChatCompletions;

    public List<ApiProviderModelPrice> Models { get; set; } = new();
    public string DefaultModel { get; set; } = string.Empty;
    public List<string> DistributionTargets { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public int SortOrder { get; set; } = int.MaxValue;

    public ApiProviderRecord Clone() =>
        new()
        {
            Id = Id,
            Name = Name,
            BaseUrl = BaseUrl,
            CredentialId = CredentialId,
            ApiKey = ApiKey,
            ApiFormat = ApiFormat,
            Models = Models.Select(model => model.Clone()).ToList(),
            DefaultModel = DefaultModel,
            DistributionTargets = DistributionTargets.ToList(),
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt,
            SortOrder = SortOrder
        };
}

public sealed class ApiProviderModelPrice
{
    public string Name { get; set; } = string.Empty;
    public decimal InputPerMillion { get; set; }
    public decimal OutputPerMillion { get; set; }
    public string Currency { get; set; } = "USD";

    public ApiProviderModelPrice Clone() =>
        new()
        {
            Name = Name,
            InputPerMillion = InputPerMillion,
            OutputPerMillion = OutputPerMillion,
            Currency = Currency
        };

    public ApiProviderModelPrice Normalized() =>
        new()
        {
            Name = Name.Trim(),
            InputPerMillion = Math.Max(0m, InputPerMillion),
            OutputPerMillion = Math.Max(0m, OutputPerMillion),
            Currency = string.IsNullOrWhiteSpace(Currency) ? "USD" : Currency.Trim().ToUpperInvariant()
        };
}

public static class ApiProviderFormats
{
    public const string OpenAIChatCompletions = "openai-chat-completions";
    public const string Anthropic = "anthropic";
    public const string OpenAIResponses = "openai-responses";

    public static string Normalize(string? format) =>
        format switch
        {
            Anthropic => Anthropic,
            OpenAIResponses => OpenAIResponses,
            _ => OpenAIChatCompletions
        };

    public static string BadgeName(string? format) =>
        Normalize(format) switch
        {
            Anthropic => "Anthropic",
            OpenAIResponses => "Responses",
            _ => "OpenAI Chat"
        };
}

public static class ApiProviderDistributionTargets
{
    public const string Codex = "codex";
    public const string Claude = "claude";
    public const string OpenCode = "openCode";
    public const string Cpa = "cpa";

    public static IReadOnlyList<string> All { get; } = new[] { Codex, Claude, OpenCode, Cpa };

    public static string Normalize(string? target) =>
        target switch
        {
            Codex => Codex,
            Claude => Claude,
            OpenCode => OpenCode,
            Cpa => Cpa,
            "opencode" => OpenCode,
            _ => string.Empty
        };

    public static bool Supports(string? target, string? format)
    {
        var normalizedTarget = Normalize(target);
        var normalizedFormat = ApiProviderFormats.Normalize(format);

        return normalizedTarget switch
        {
            Codex => normalizedFormat == ApiProviderFormats.OpenAIResponses,
            Claude => true,
            OpenCode => true,
            Cpa => normalizedFormat == ApiProviderFormats.OpenAIChatCompletions ||
                normalizedFormat == ApiProviderFormats.OpenAIResponses,
            _ => false
        };
    }

    public static string DisplayName(string target) =>
        Normalize(target) switch
        {
            Codex => "Codex",
            Claude => "Claude",
            OpenCode => "OpenCode",
            Cpa => "CPA",
            _ => target
        };

    public static string IncompatibilityReason(string target, string format) =>
        Normalize(target) switch
        {
            Codex => "Codex 上游仅支持 OpenAI Responses 接口。",
            Cpa => "CPA 目前仅接收 OpenAI 兼容格式。",
            _ => "当前接口格式不兼容。"
        };
}
