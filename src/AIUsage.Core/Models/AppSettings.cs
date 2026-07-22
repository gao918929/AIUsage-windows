namespace AIUsage.Core.Models;

public sealed record AppSettings
{
    public static AppSettings Default { get; } = new();

    public string Theme { get; init; } = "system";

    public string Language { get; init; } = "en";

    public int AutoRefreshSeconds { get; init; } = 30;
}
