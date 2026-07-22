using System.Collections.ObjectModel;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AIUsage.Windows.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly JsonSettingsStore settingsStore;

    public ObservableCollection<SettingsOptionViewModel> ThemeOptions { get; } = new()
    {
        new("system", "跟随系统", "使用 Windows 当前浅色或深色模式。"),
        new("light", "浅色", "始终使用浅色界面。"),
        new("dark", "深色", "始终使用深色界面。")
    };

    public ObservableCollection<SettingsOptionViewModel> LanguageOptions { get; } = new()
    {
        new("zh-CN", "中文", "默认语言，适合中文 Windows 环境。"),
        new("en-US", "English", "保留给后续英文界面。")
    };

    public ObservableCollection<SettingsOptionViewModel> CurrencyOptions { get; } = new()
    {
        new("USD", "美元 USD", "按美元展示成本。"),
        new("CNY", "人民币 CNY", "按人民币展示成本。"),
        new("HKD", "港币 HKD", "按港币展示成本。"),
        new("EUR", "欧元 EUR", "按欧元展示成本。"),
        new("JPY", "日元 JPY", "按日元展示成本。")
    };

    [ObservableProperty]
    public partial SettingsOptionViewModel? SelectedThemeOption { get; set; }

    [ObservableProperty]
    public partial SettingsOptionViewModel? SelectedLanguageOption { get; set; }

    [ObservableProperty]
    public partial SettingsOptionViewModel? SelectedCurrencyOption { get; set; }

    [ObservableProperty]
    public partial double AutoRefreshSeconds { get; set; } = AppSettings.Default.AutoRefreshSeconds;

    [ObservableProperty]
    public partial bool AllowLanProxy { get; set; } = AppSettings.Default.AllowLanProxy;

    [ObservableProperty]
    public partial bool NotificationsEnabled { get; set; } = AppSettings.Default.NotificationsEnabled;

    [ObservableProperty]
    public partial bool UpdateChecksEnabled { get; set; } = AppSettings.Default.UpdateChecksEnabled;

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "正在准备设置。";

    [ObservableProperty]
    public partial string LastSavedText { get; set; } = "尚未保存";

    public string SettingsFilePath { get; }

    public string SettingsDirectoryPath { get; }

    public SettingsViewModel()
        : this(WindowsAppPaths.Create().SettingsFile)
    {
    }

    internal SettingsViewModel(string settingsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);

        SettingsFilePath = settingsFilePath;
        SettingsDirectoryPath = Path.GetDirectoryName(settingsFilePath) ?? string.Empty;
        settingsStore = new JsonSettingsStore(settingsFilePath);

        ApplySettings(AppSettings.Default);
        StatusMessage = "已加载默认设置，点击保存会写入 settings.json。";
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var existedBeforeLoad = File.Exists(SettingsFilePath);
            var settings = await settingsStore.LoadAsync(cancellationToken).ConfigureAwait(true);

            ApplySettings(settings);
            StatusMessage = existedBeforeLoad
                ? "已读取本机 settings.json。"
                : "尚未找到 settings.json，已使用默认设置。";
            LastSavedText = existedBeforeLoad
                ? $"上次读取：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}"
                : "尚未保存";
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载失败：{ex.Message}";
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            IsSaving = true;

            var settings = BuildSettings().Normalize();
            await settingsStore.SaveAsync(settings, cancellationToken).ConfigureAwait(true);

            ApplySettings(settings);
            LastSavedText = $"已保存：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}";
            StatusMessage = $"设置已保存到 {SettingsFilePath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存失败：{ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    public void ResetToDefaults()
    {
        ApplySettings(AppSettings.Default);
        StatusMessage = "已恢复默认选项，点击保存后写入 settings.json。";
    }

    private AppSettings BuildSettings()
    {
        var refreshSeconds = double.IsFinite(AutoRefreshSeconds)
            ? (int)Math.Round(AutoRefreshSeconds, MidpointRounding.AwayFromZero)
            : AppSettings.Default.AutoRefreshSeconds;

        return AppSettings.Default with
        {
            Theme = SelectedThemeOption?.Value ?? AppSettings.Default.Theme,
            Language = SelectedLanguageOption?.Value ?? AppSettings.Default.Language,
            AutoRefreshSeconds = Math.Clamp(refreshSeconds, 5, 3600),
            Currency = SelectedCurrencyOption?.Value ?? AppSettings.Default.Currency,
            AllowLanProxy = AllowLanProxy,
            NotificationsEnabled = NotificationsEnabled,
            UpdateChecksEnabled = UpdateChecksEnabled
        };
    }

    private void ApplySettings(AppSettings settings)
    {
        var normalized = settings.Normalize();

        SelectedThemeOption = FindOption(ThemeOptions, normalized.Theme, AppSettings.Default.Theme);
        SelectedLanguageOption = FindOption(LanguageOptions, normalized.Language, AppSettings.Default.Language);
        SelectedCurrencyOption = FindOption(CurrencyOptions, normalized.Currency, AppSettings.Default.Currency);
        AutoRefreshSeconds = normalized.AutoRefreshSeconds;
        AllowLanProxy = normalized.AllowLanProxy;
        NotificationsEnabled = normalized.NotificationsEnabled;
        UpdateChecksEnabled = normalized.UpdateChecksEnabled;
    }

    private static SettingsOptionViewModel FindOption(
        IEnumerable<SettingsOptionViewModel> options,
        string value,
        string fallback)
    {
        return options.FirstOrDefault(option => string.Equals(option.Value, value, StringComparison.OrdinalIgnoreCase)) ??
            options.First(option => string.Equals(option.Value, fallback, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record SettingsOptionViewModel(string Value, string Label, string Description);
