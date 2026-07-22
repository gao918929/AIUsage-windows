using AIUsage.Core.Models;
using Microsoft.UI.Xaml.Controls;

namespace AIUsage.Windows.Views;

public sealed partial class PlaceholderPage : Page
{
    private static readonly IReadOnlyDictionary<AppSectionId, AppSection> Sections =
        AppSection.DefaultNavigation.ToDictionary(section => section.Id);

    public PlaceholderPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        var section = e.Parameter is AppSectionId sectionId ? sectionId : AppSectionId.Dashboard;
        var appSection = Sections.TryGetValue(section, out var configuredSection)
            ? configuredSection
            : Sections[AppSectionId.Dashboard];

        TitleText.Text = appSection.Title;
        BodyText.Text = string.IsNullOrWhiteSpace(appSection.Group)
            ? "Shell route is available for the Windows port."
            : $"{appSection.Group} route is available for the Windows port.";
        StatusText.Text = $"{appSection.Title} is ready for its WinUI view and runtime adapter.";
    }
}
