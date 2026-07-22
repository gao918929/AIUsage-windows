using System;
using System.Collections.Generic;
using System.Linq;

namespace AIUsage.Core.Models;

public enum DashboardCardStatus
{
    Healthy,
    Watch,
    Critical
}

public enum DashboardAlertTone
{
    Neutral,
    Watch,
    Critical
}

public sealed record DashboardCard(
    string ProviderId,
    string ProviderName,
    double RemainingRatio,
    decimal CostUsd,
    long InputTokens,
    long OutputTokens,
    DateTimeOffset FetchedAt,
    DashboardCardStatus Status)
{
    public long TotalTokens => InputTokens + OutputTokens;

    public double RemainingPercent => Math.Round(RemainingRatio * 100d, 1, MidpointRounding.AwayFromZero);
}

public sealed record DashboardAlert(
    string Id,
    DashboardAlertTone Tone,
    string ProviderId,
    string Title,
    string Message);

public sealed record DashboardOverview(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<DashboardCard> Cards,
    IReadOnlyList<DashboardAlert> Alerts,
    decimal TotalCostUsd,
    long TotalTokens)
{
    public static DashboardOverview Empty { get; } = new(
        DateTimeOffset.UnixEpoch,
        Array.Empty<DashboardCard>(),
        Array.Empty<DashboardAlert>(),
        0m,
        0);

    public int AttentionCount => Cards.Count(card => card.Status is DashboardCardStatus.Watch or DashboardCardStatus.Critical);

    public int CriticalCount => Cards.Count(card => card.Status == DashboardCardStatus.Critical);
}
