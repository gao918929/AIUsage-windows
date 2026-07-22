using System;
using System.Linq;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using Xunit;

namespace AIUsage.Tests;

public sealed class UsageNormalizerTests
{
    [Fact]
    public void NormalizerAggregatesCostTokensAndLowQuotaAlerts()
    {
        var now = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero);
        var snapshots = new[]
        {
            new ProviderUsageSnapshot("codex", "Codex", 0.18, 12.5m, 1000, 2400, now),
            new ProviderUsageSnapshot("claude", "Claude", 0.72, 5.25m, 600, 900, now)
        };

        var overview = UsageNormalizer.BuildDashboard(snapshots, lowQuotaThreshold: 0.2);

        Assert.Equal(2, overview.Cards.Count);
        Assert.Equal(17.75m, overview.TotalCostUsd);
        Assert.Equal(4900, overview.TotalTokens);
        Assert.Single(overview.Alerts);
        Assert.Equal("codex", overview.Alerts[0].ProviderId);
    }

    [Fact]
    public void NormalizerOrdersCardsByProviderName()
    {
        var now = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero);
        var snapshots = new[]
        {
            new ProviderUsageSnapshot("warp", "Warp", 0.80, 1m, 1, 2, now),
            new ProviderUsageSnapshot("claude", "Claude", 0.80, 1m, 3, 4, now),
            new ProviderUsageSnapshot("codex", "Codex", 0.80, 1m, 5, 6, now)
        };

        var overview = UsageNormalizer.BuildDashboard(snapshots);

        Assert.Equal(new[] { "Claude", "Codex", "Warp" }, overview.Cards.Select(card => card.ProviderName));
    }

    [Fact]
    public void NormalizerMarksThresholdBoundaryAsLowQuota()
    {
        var now = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero);
        var snapshots = new[]
        {
            new ProviderUsageSnapshot("cursor", "Cursor", 0.20, 0m, 0, 0, now)
        };

        var overview = UsageNormalizer.BuildDashboard(snapshots, lowQuotaThreshold: 0.2);

        Assert.Single(overview.Alerts);
        Assert.Equal("cursor:low-quota", overview.Alerts[0].Id);
    }

    [Fact]
    public void NormalizerRejectsInvalidLowQuotaThresholds()
    {
        var snapshots = Array.Empty<ProviderUsageSnapshot>();

        Assert.Throws<ArgumentOutOfRangeException>(() => UsageNormalizer.BuildDashboard(snapshots, lowQuotaThreshold: -0.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => UsageNormalizer.BuildDashboard(snapshots, lowQuotaThreshold: 1.01));
    }
}
