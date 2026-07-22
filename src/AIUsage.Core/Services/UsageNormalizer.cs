using System;
using System.Collections.Generic;
using System.Linq;
using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

public static class UsageNormalizer
{
    public static DashboardOverview BuildDashboard(
        IEnumerable<ProviderUsageSnapshot> snapshots,
        double lowQuotaThreshold = 0.2,
        DateTimeOffset? generatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        if (double.IsNaN(lowQuotaThreshold) || lowQuotaThreshold < 0d || lowQuotaThreshold > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(lowQuotaThreshold), "Low quota threshold must be between 0 and 1.");
        }

        var orderedSnapshots = snapshots
            .OrderBy(snapshot => snapshot.ProviderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(snapshot => snapshot.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var cards = new List<DashboardCard>(orderedSnapshots.Length);
        var alerts = new List<DashboardAlert>();
        decimal totalCostUsd = 0m;
        long totalTokens = 0;

        foreach (var snapshot in orderedSnapshots)
        {
            totalCostUsd += snapshot.CostUsd;
            totalTokens += snapshot.TotalTokens;

            var status = ResolveStatus(snapshot.RemainingRatio, lowQuotaThreshold);
            cards.Add(
                new DashboardCard(
                    snapshot.ProviderId,
                    snapshot.ProviderName,
                    snapshot.RemainingRatio,
                    snapshot.CostUsd,
                    snapshot.InputTokens,
                    snapshot.OutputTokens,
                    snapshot.FetchedAt,
                    status));

            if (status is DashboardCardStatus.Watch or DashboardCardStatus.Critical)
            {
                alerts.Add(
                    new DashboardAlert(
                        $"{snapshot.ProviderId}:low-quota",
                        status == DashboardCardStatus.Critical ? DashboardAlertTone.Critical : DashboardAlertTone.Watch,
                        snapshot.ProviderId,
                        BuildAlertTitle(snapshot.ProviderName, status),
                        BuildAlertMessage(snapshot)));
            }
        }

        return new DashboardOverview(
            generatedAt ?? DateTimeOffset.UtcNow,
            cards.ToArray(),
            alerts.ToArray(),
            decimal.Round(totalCostUsd, 2, MidpointRounding.AwayFromZero),
            totalTokens);
    }

    private static DashboardCardStatus ResolveStatus(double remainingRatio, double lowQuotaThreshold)
    {
        if (remainingRatio <= 0d)
        {
            return DashboardCardStatus.Critical;
        }

        if (remainingRatio <= lowQuotaThreshold * 0.5d)
        {
            return DashboardCardStatus.Critical;
        }

        if (remainingRatio <= lowQuotaThreshold)
        {
            return DashboardCardStatus.Watch;
        }

        return DashboardCardStatus.Healthy;
    }

    private static string BuildAlertTitle(string providerName, DashboardCardStatus status)
    {
        return status == DashboardCardStatus.Critical
            ? $"{providerName} needs attention"
            : $"{providerName} is getting tight";
    }

    private static string BuildAlertMessage(ProviderUsageSnapshot snapshot)
    {
        return $"Remaining {snapshot.RemainingPercent:0.#}% with {snapshot.TotalTokens} tracked tokens.";
    }
}
