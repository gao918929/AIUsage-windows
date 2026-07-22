using AIUsage.Windows.ViewModels;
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

    private void LoadDashboard()
    {
        ViewModel.LoadSampleData();
        Bindings.Update();
    }
}
