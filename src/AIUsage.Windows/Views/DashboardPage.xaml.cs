using AIUsage.Windows.ViewModels;
using AIUsage.Core.Models;
using Microsoft.UI.Xaml.Controls;

namespace AIUsage.Windows.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; } = new();

    public DashboardPage()
    {
        InitializeComponent();
        LoadDashboard();
    }

    private void RefreshButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        LoadDashboard();
    }

    private void OpenSubscriptionsButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        AIUsage.Windows.App.MainWindow?.NavigateToSection(AppSectionId.Subscriptions);
    }

    private void OpenAccountDetailsButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        AIUsage.Windows.App.MainWindow?.NavigateToSection(AppSectionId.Subscriptions);
    }

    private void LoadDashboard()
    {
        ViewModel.Refresh();
        Bindings.Update();
    }
}
