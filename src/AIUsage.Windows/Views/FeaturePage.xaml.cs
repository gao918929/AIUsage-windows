using AIUsage.Core.Models;
using AIUsage.Windows.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AIUsage.Windows.Views;

public sealed partial class FeaturePage : Page
{
    public FeaturePageViewModel ViewModel { get; } = new();

    public FeaturePage()
    {
        InitializeComponent();
    }

    public void LoadSection(AppSectionId section)
    {
        ViewModel.Load(section);
        Bindings.Update();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        var section = e.Parameter is AppSectionId sectionId
            ? sectionId
            : AppSectionId.Subscriptions;

        LoadSection(section);
    }

    private async void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FeatureActionViewModel action })
        {
            await ViewModel.ExecuteActionAsync(action);
            Bindings.Update();
        }
    }
}
