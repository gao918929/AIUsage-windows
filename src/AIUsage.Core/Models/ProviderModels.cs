using System;

namespace AIUsage.Core.Models;

public enum ProviderKind
{
    Subscription,
    LocalCost,
    Gateway,
    Link
}

public sealed record ProviderDescriptor(
    string Id,
    string DisplayName,
    string Description,
    ProviderKind Kind = ProviderKind.Subscription)
{
    public bool IsLocalLedger => Kind is ProviderKind.LocalCost or ProviderKind.Gateway;
}

public sealed record ProviderUsageSnapshot(
    string ProviderId,
    string ProviderName,
    double RemainingRatio,
    decimal CostUsd,
    long InputTokens,
    long OutputTokens,
    DateTimeOffset FetchedAt)
{
    public long TotalTokens => InputTokens + OutputTokens;

    public double RemainingPercent => Math.Round(RemainingRatio * 100d, 1, MidpointRounding.AwayFromZero);
}
