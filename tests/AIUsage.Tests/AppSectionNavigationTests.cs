using AIUsage.Core.Models;

namespace AIUsage.Tests;

public sealed class AppSectionNavigationTests
{
    [Fact]
    public void DefaultNavigationItemsMatchWindowsShellSections()
    {
        Assert.Equal(
            new[]
            {
                AppSectionId.Dashboard,
                AppSectionId.Subscriptions,
                AppSectionId.CpaGateway,
                AppSectionId.ApiProviders,
                AppSectionId.Claude,
                AppSectionId.Codex,
                AppSectionId.OpenCode,
                AppSectionId.UsageStats,
                AppSectionId.CallAnalytics,
                AppSectionId.Inbox,
                AppSectionId.Settings
            },
            AppSection.DefaultNavigation.Select(section => section.Id));
    }

    [Fact]
    public void SettingsAndDashboardArePinned()
    {
        var pinned = AppSection.DefaultNavigation.Where(section => !section.IsHideable).Select(section => section.Id);

        Assert.Equal(new[] { AppSectionId.Dashboard, AppSectionId.Settings }, pinned);
    }

    [Fact]
    public void DefaultNavigationTitlesAreChineseForWindowsShell()
    {
        foreach (var section in AppSection.DefaultNavigation)
        {
            Assert.Equal(WindowsFeatureScanner.TitleFor(section.Id), section.Title);
        }
    }
}
