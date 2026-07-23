using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AIUsage.Windows.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly List<NavigationItemViewModel> navigationItems;

    [ObservableProperty]
    public partial AppSectionId SelectedSection { get; set; } = AppSectionId.Dashboard;

    public ShellViewModel()
    {
        navigationItems = CreateNavigationItems();
    }

    public IReadOnlyList<NavigationItemViewModel> NavigationItems => navigationItems;

    public NavigationItemViewModel SelectedNavigationItem =>
        navigationItems.First(item => item.Section == SelectedSection);

    public void SelectSection(AppSectionId section)
    {
        if (navigationItems.Any(item => item.Section == section))
        {
            SelectedSection = section;
        }
    }

    partial void OnSelectedSectionChanged(AppSectionId value)
    {
        OnPropertyChanged(nameof(SelectedNavigationItem));
    }

    private static List<NavigationItemViewModel> CreateNavigationItems()
    {
        return AppSection.DefaultNavigation
            .Select(section => new NavigationItemViewModel(
                section.Id,
                WindowsFeatureScanner.TitleFor(section.Id),
                IconFor(section.Id),
                ProviderAssetFor(section.Id),
                TintBrushFor(section.Id),
                GroupFor(section.Id),
                section.IsHideable))
            .ToList();
    }

    private static string? GroupFor(AppSectionId section)
    {
        return section switch
        {
            AppSectionId.Claude or AppSectionId.Codex or AppSectionId.OpenCode => "代理",
            _ => null
        };
    }

    private static string IconFor(AppSectionId section)
    {
        return section switch
        {
            AppSectionId.Dashboard => "\uE9F9",
            AppSectionId.Subscriptions => "\uE716",
            AppSectionId.CpaGateway => string.Empty,
            AppSectionId.ApiProviders => "\uE7B8",
            AppSectionId.Claude => string.Empty,
            AppSectionId.Codex => string.Empty,
            AppSectionId.OpenCode => string.Empty,
            AppSectionId.UsageStats => "\uE9D2",
            AppSectionId.CallAnalytics => "\uE950",
            AppSectionId.Inbox => "\uE7E7",
            AppSectionId.Settings => "\uE713",
            _ => "\uE10F"
        };
    }

    private static string? ProviderAssetFor(AppSectionId section)
    {
        return section switch
        {
            AppSectionId.CpaGateway => "cliproxyapi.svg",
            AppSectionId.Codex => "codex.png",
            AppSectionId.Claude => "claude.svg",
            AppSectionId.OpenCode => "opencode.svg",
            _ => null
        };
    }

    private static string TintBrushFor(AppSectionId section)
    {
        return section switch
        {
            AppSectionId.Dashboard => "AIUsageNavBlueBrush",
            AppSectionId.Subscriptions => "AIUsageNavIndigoBrush",
            AppSectionId.CpaGateway => "AIUsageNavPurpleBrush",
            AppSectionId.ApiProviders => "AIUsageNavTealBrush",
            AppSectionId.Claude => "AIUsageNavPrimaryBrush",
            AppSectionId.Codex => "AIUsageNavPrimaryBrush",
            AppSectionId.OpenCode => "AIUsageNavPrimaryBrush",
            AppSectionId.UsageStats => "AIUsageNavGreenBrush",
            AppSectionId.CallAnalytics => "AIUsageNavPurpleBrush",
            AppSectionId.Inbox => "AIUsageNavOrangeBrush",
            AppSectionId.Settings => "AIUsageNavGrayBrush",
            _ => "AIUsageNavGrayBrush"
        };
    }
}
