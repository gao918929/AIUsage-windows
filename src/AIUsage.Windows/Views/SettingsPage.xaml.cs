using System.Diagnostics;
using AIUsage.Windows.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AIUsage.Windows.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; } = new();

    public SettingsPage()
    {
        InitializeComponent();
    }

    private async void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= SettingsPage_Loaded;
        await ViewModel.LoadAsync();
        Bindings.Update();
    }

    private async void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync();
        Bindings.Update();
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ResetToDefaults();
        Bindings.Update();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SaveAsync();
        Bindings.Update();
    }

    private void OpenSettingsDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ViewModel.SettingsDirectoryPath);

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = ViewModel.SettingsDirectoryPath,
            UseShellExecute = true
        });
    }
}
