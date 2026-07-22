using System;
using System.Linq;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using Xunit;

namespace AIUsage.Tests;

public sealed class ProviderRegistryTests
{
    [Fact]
    public void DefaultRegistryContainsExpectedProvidersInStableOrder()
    {
        var ids = ProviderRegistry.CreateDefault().Providers.Select(provider => provider.Id).ToArray();

        Assert.Equal(
            new[]
            {
                "antigravity",
                "claude",
                "codex-cost",
                "codex",
                "copilot",
                "cursor",
                "droid",
                "gemini",
                "kimi",
                "kiro",
                "minimax",
                "opencode",
                "api-openai-compatible",
                "api-anthropic",
                "api-gemini",
                "warp"
            },
            ids);
    }

    [Fact]
    public void DefaultRegistryIncludesApiProviderLinkNodes()
    {
        var registry = ProviderRegistry.CreateDefault();

        var links = registry.Providers
            .Where(provider => provider.Kind == ProviderKind.Link)
            .Select(provider => provider.Id)
            .ToArray();

        Assert.Equal(
            new[] { "api-openai-compatible", "api-anthropic", "api-gemini" },
            links);
    }

    [Fact]
    public void LookupReturnsRequestedProviderOnly()
    {
        var registry = ProviderRegistry.CreateDefault();

        var provider = registry.GetProvider("gemini");

        Assert.NotNull(provider);
        Assert.Equal("gemini", provider.Id);
        Assert.Equal(new[] { "gemini" }, registry.ProvidersFor(new[] { "gemini" }).Select(item => item.Id));
    }

    [Fact]
    public void ProvidersForPreservesRegistryOrder()
    {
        var registry = ProviderRegistry.CreateDefault();

        var providers = registry.ProvidersFor(new[] { "warp", "codex", "claude" }).Select(provider => provider.Id);

        Assert.Equal(new[] { "claude", "codex", "warp" }, providers);
    }

    [Fact]
    public void RegistryRejectsDuplicateProviderIds()
    {
        var providers = new[]
        {
            new ProviderDescriptor("codex", "Codex", "Codex usage"),
            new ProviderDescriptor("CODEX", "Codex duplicate", "Duplicate usage")
        };

        Assert.Throws<ArgumentException>(() => new ProviderRegistry(providers));
    }
}
