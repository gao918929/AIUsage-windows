using System;
using System.Collections.Generic;
using System.Linq;
using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

public sealed class ProviderRegistry
{
    private static readonly ProviderDescriptor[] DefaultProviders =
    {
        new("antigravity", "Antigravity", "Antigravity per-model quota usage"),
        new("claude", "Claude", "Claude Gateway usage archive token and cost ledger"),
        new("codex-cost", "Codex", "Two-track Codex ledger: proxy usage + non-proxy token usage", ProviderKind.LocalCost),
        new("codex", "Codex", "OpenAI Codex CLI quota windows"),
        new("copilot", "GitHub Copilot", "GitHub Copilot quota usage"),
        new("cursor", "Cursor", "Cursor AI usage quota"),
        new("droid", "Droid", "Factory Droid token quota usage"),
        new("gemini", "Gemini CLI", "Google Gemini CLI quota usage"),
        new("kimi", "Kimi Code", "Kimi Code subscription usage and rate limits"),
        new("kiro", "Kiro", "Kiro app quota usage"),
        new("minimax", "MiniMax Token Plan", "MiniMax Token Plan subscription usage and rate limits"),
        new("opencode", "OpenCode", "Local OpenCode session ledger: tokens and models.dev-priced cost", ProviderKind.LocalCost),
        new("api-openai-compatible", "OpenAI-compatible API", "Reusable API provider link for OpenAI-compatible upstreams", ProviderKind.Link),
        new("api-anthropic", "Anthropic API", "Reusable API provider link for Anthropic Messages upstreams", ProviderKind.Link),
        new("api-gemini", "Gemini API", "Reusable API provider link for Gemini-compatible upstreams", ProviderKind.Link),
        new("warp", "Warp", "Warp terminal AI request quota")
    };

    private readonly IReadOnlyList<ProviderDescriptor> _providers;
    private readonly IReadOnlyDictionary<string, ProviderDescriptor> _providersById;

    public ProviderRegistry(IEnumerable<ProviderDescriptor> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var list = new List<ProviderDescriptor>();
        var index = new Dictionary<string, ProviderDescriptor>(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in providers)
        {
            ArgumentNullException.ThrowIfNull(provider);

            if (string.IsNullOrWhiteSpace(provider.Id))
            {
                throw new ArgumentException("Provider id cannot be empty.", nameof(providers));
            }

            if (index.ContainsKey(provider.Id))
            {
                throw new ArgumentException($"Duplicate provider id '{provider.Id}'.", nameof(providers));
            }

            list.Add(provider);
            index.Add(provider.Id, provider);
        }

        _providers = list.AsReadOnly();
        _providersById = index;
    }

    public IReadOnlyList<ProviderDescriptor> Providers => _providers;

    public static ProviderRegistry CreateDefault() => new(DefaultProviders);

    public ProviderDescriptor? GetProvider(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        _providersById.TryGetValue(id, out var provider);
        return provider;
    }

    public IReadOnlyList<ProviderDescriptor> ProvidersFor(IEnumerable<string>? ids)
    {
        if (ids is null)
        {
            throw new ArgumentNullException(nameof(ids));
        }

        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                wanted.Add(id);
            }
        }

        if (wanted.Count == 0)
        {
            return Array.Empty<ProviderDescriptor>();
        }

        return _providers.Where(provider => wanted.Contains(provider.Id)).ToArray();
    }
}
