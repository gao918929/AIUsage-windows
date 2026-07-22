using AIUsage.Windows.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace AIUsage.Windows.Views;

public sealed partial class CpaGatewayPage : Page
{
    public CpaGatewayPageViewModel ViewModel { get; } = new();

    public CpaGatewayPage()
    {
        InitializeComponent();
    }

    private void ToggleRuntimeButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleRuntime();
        Bindings.Update();
    }

    private void RefreshModelsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RefreshModels();
        Bindings.Update();
    }

    private void AddAccountButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.AddAccount();
        Bindings.Update();
    }

    private void ProbeAccountsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ProbeAllAccounts();
        Bindings.Update();
    }

    private void RefreshAccountsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RefreshAccounts();
        Bindings.Update();
    }

    private void ConnectCandidateButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GatewayCandidateAccountViewModel candidate })
        {
            ViewModel.ConnectCandidate(candidate);
            Bindings.Update();
        }
    }

    private void DiscardConnectionsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.DiscardConnections();
        Bindings.Update();
    }

    private void ApplyConnectionsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyConnections();
        Bindings.Update();
    }

    private void CopyEndpointButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GatewayEndpointViewModel endpoint })
        {
            CopyText(endpoint.FullEndpoint);
            ViewModel.MarkCopied(endpoint.Title + " 接口");
            Bindings.Update();
        }
    }

    private void ApplyRuntimeSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyRuntimeSettings();
        Bindings.Update();
    }

    private async void RegenerateKeyButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RegenerateDefaultClientKeyAsync();
        Bindings.Update();
    }

    private async void CopyClientKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GatewayClientKeyViewModel key })
        {
            CopyText(await ViewModel.ResolveClientKeyClipboardTextAsync(key));
            Bindings.Update();
        }
    }

    private void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CheckUpdates();
        Bindings.Update();
    }

    private void OpenRuntimeDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.OpenRuntimeDirectory();
        Bindings.Update();
    }

    private void CopyDiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        CopyText(ViewModel.BuildDiagnosticsSummary());
        ViewModel.MarkCopied("CPA 诊断摘要");
        Bindings.Update();
    }

    private static void CopyText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }
}
