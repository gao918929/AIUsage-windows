using System.Net;
using System.Text.Json;
using AIUsage.Core.Services;

namespace AIUsage.Windows.Services;

public sealed class ApiProviderCpaLinkStore
{
    public const string FileName = "api-provider-cpa-links.json";

    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public ApiProviderCpaLinkStore(WindowsAppPaths paths)
        : this(Path.Combine(paths.SettingsDirectory, FileName))
    {
    }

    public ApiProviderCpaLinkStore(string storePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storePath);
        StorePath = storePath;
    }

    public string StorePath { get; }

    public string? CpaNameFor(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return null;
        }

        var links = Load();
        return links.TryGetValue(providerId.Trim(), out var cpaName) ? cpaName : null;
    }

    public bool HasLink(string providerId) => CpaNameFor(providerId) is not null;

    public void SetLink(string providerId, string cpaName)
    {
        var normalizedProviderId = providerId.Trim();
        var normalizedCpaName = cpaName.Trim();
        if (string.IsNullOrWhiteSpace(normalizedProviderId) || string.IsNullOrWhiteSpace(normalizedCpaName))
        {
            return;
        }

        var links = Load();
        links[normalizedProviderId] = normalizedCpaName;
        Save(links);
    }

    public void RemoveLink(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        var links = Load();
        if (links.Remove(providerId.Trim()))
        {
            Save(links);
        }
    }

    private Dictionary<string, string> Load()
    {
        if (!File.Exists(StorePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            var json = File.ReadAllText(StorePath);
            var file = JsonSerializer.Deserialize<CpaLinkStoreFile>(json, JsonOptions);
            return new Dictionary<string, string>(
                file?.Links ?? new Dictionary<string, string>(),
                StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void Save(IReadOnlyDictionary<string, string> links)
    {
        var directory = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var file = new CpaLinkStoreFile
        {
            Version = CurrentVersion,
            Links = links
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
        };

        var json = JsonSerializer.Serialize(file, JsonOptions)
            .ReplaceLineEndings(Environment.NewLine);
        var temporaryPath = StorePath + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, StorePath, overwrite: true);
    }

    private sealed class CpaLinkStoreFile
    {
        public int Version { get; set; } = CurrentVersion;
        public Dictionary<string, string> Links { get; set; } = new();
    }
}

public static class ApiProviderCpaLoopGuard
{
    public const string ManagedProviderId = "aiusage.cliproxyapi.gateway";
    public const int DefaultCpaPort = 17860;

    public static string? BlockReason(ApiProviderRecord provider, int cpaPort = DefaultCpaPort)
    {
        ArgumentNullException.ThrowIfNull(provider);

        if (string.Equals(provider.Id.Trim(), ManagedProviderId, StringComparison.Ordinal))
        {
            return "「CPA 网关」主配置不能再分发回 CPA（会形成回环）。";
        }

        return PointsToLocalCpa(provider.BaseUrl, cpaPort)
            ? "Base URL 指向本机 CPA，分发回去会形成回环。"
            : null;
    }

    public static bool PointsToLocalCpa(string baseUrl, int cpaPort)
    {
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var port = uri.IsDefaultPort
            ? string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80
            : uri.Port;
        if (port != cpaPort)
        {
            return false;
        }

        var host = uri.Host.Trim('[', ']').ToLowerInvariant();
        if (host is "localhost" or "0.0.0.0")
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }
}
