using System.Collections.ObjectModel;
using System.Globalization;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AIUsage.Windows.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    [ObservableProperty]
    public partial DashboardOverview Overview { get; set; } = DashboardOverview.Empty;

    public ObservableCollection<DashboardProviderCardViewModel> Cards { get; } = new();

    public ObservableCollection<DashboardAlertItemViewModel> Alerts { get; } = new();

    public string TotalCostText => Overview.TotalCostUsd.ToString("C2", CultureInfo.CurrentCulture);

    public string TotalTokensText => Overview.TotalTokens.ToString("N0", CultureInfo.CurrentCulture);

    public string AttentionText => Overview.AttentionCount.ToString("N0", CultureInfo.CurrentCulture);

    public string GeneratedAtText => Overview.GeneratedAt == DateTimeOffset.UnixEpoch
        ? "No usage snapshot loaded"
        : $"Updated {Overview.GeneratedAt.ToLocalTime():g}";

    public void LoadSampleData()
    {
        var snapshots = new[]
        {
            new ProviderUsageSnapshot("codex", "Codex", 0.18, 12.5m, 1000, 2400, DateTimeOffset.UtcNow),
            new ProviderUsageSnapshot("claude", "Claude", 0.72, 5.25m, 600, 900, DateTimeOffset.UtcNow)
        };

        Overview = UsageNormalizer.BuildDashboard(snapshots, 0.2);
    }

    partial void OnOverviewChanged(DashboardOverview value)
    {
        Cards.Clear();
        foreach (var card in value.Cards)
        {
            Cards.Add(DashboardProviderCardViewModel.FromCard(card));
        }

        Alerts.Clear();
        foreach (var alert in value.Alerts)
        {
            Alerts.Add(DashboardAlertItemViewModel.FromAlert(alert));
        }

        OnPropertyChanged(nameof(TotalCostText));
        OnPropertyChanged(nameof(TotalTokensText));
        OnPropertyChanged(nameof(AttentionText));
        OnPropertyChanged(nameof(GeneratedAtText));
    }
}

public sealed record DashboardProviderCardViewModel(
    string ProviderName,
    string StatusText,
    string RemainingText,
    string CostText,
    string TokensText,
    string FetchedAtText)
{
    public static DashboardProviderCardViewModel FromCard(DashboardCard card)
    {
        return new DashboardProviderCardViewModel(
            card.ProviderName,
            FormatStatus(card.Status),
            $"{card.RemainingPercent:0.#}% remaining",
            card.CostUsd.ToString("C2", CultureInfo.CurrentCulture),
            $"{card.TotalTokens.ToString("N0", CultureInfo.CurrentCulture)} tokens",
            card.FetchedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
    }

    private static string FormatStatus(DashboardCardStatus status)
    {
        return status switch
        {
            DashboardCardStatus.Healthy => "Healthy",
            DashboardCardStatus.Watch => "Watch",
            DashboardCardStatus.Critical => "Critical",
            _ => status.ToString()
        };
    }
}

public sealed record DashboardAlertItemViewModel(
    string Title,
    string Message,
    string ToneText)
{
    public static DashboardAlertItemViewModel FromAlert(DashboardAlert alert)
    {
        return new DashboardAlertItemViewModel(
            alert.Title,
            alert.Message,
            FormatTone(alert.Tone));
    }

    private static string FormatTone(DashboardAlertTone tone)
    {
        return tone switch
        {
            DashboardAlertTone.Neutral => "Info",
            DashboardAlertTone.Watch => "Watch",
            DashboardAlertTone.Critical => "Critical",
            _ => tone.ToString()
        };
    }
}
