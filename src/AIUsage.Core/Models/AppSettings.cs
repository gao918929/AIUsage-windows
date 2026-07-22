namespace AIUsage.Core.Models;

public sealed record AppSettings
{
    public static AppSettings Default { get; } = new();

    public string Theme { get; init; } = "system";

    public string Language { get; init; } = "zh-CN";

    public int AutoRefreshSeconds { get; init; } = 30;

    public bool IsSidebarVisible { get; init; } = true;

    public string Currency { get; init; } = "USD";

    public bool AllowLanProxy { get; init; }

    public bool NotificationsEnabled { get; init; } = true;

    public bool UpdateChecksEnabled { get; init; } = true;

    public AppSettings Normalize() =>
        this with
        {
            Theme = NormalizeTheme(Theme),
            Language = string.IsNullOrWhiteSpace(Language) ? Default.Language : Language.Trim(),
            AutoRefreshSeconds = AutoRefreshSeconds is >= 5 and <= 3600
                ? AutoRefreshSeconds
                : Default.AutoRefreshSeconds,
            Currency = NormalizeCurrency(Currency)
        };

    private static string NormalizeTheme(string? value)
    {
        if (string.Equals(value, "system", System.StringComparison.OrdinalIgnoreCase))
        {
            return "system";
        }

        if (string.Equals(value, "light", System.StringComparison.OrdinalIgnoreCase))
        {
            return "light";
        }

        if (string.Equals(value, "dark", System.StringComparison.OrdinalIgnoreCase))
        {
            return "dark";
        }

        return Default.Theme;
    }

    private static string NormalizeCurrency(string? value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        return normalized?.Length == 3 ? normalized : Default.Currency;
    }
}
