using AIUsage.Core.Models;
using AIUsage.Windows.Services;
using AIUsage.Windows.ViewModels;
using AIUsage.Windows.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AIUsage.Windows;

public sealed partial class MainWindow : Window
{
    private readonly TrayIconService trayIconService = new();
    private readonly WindowStateService windowStateService;
    private bool suppressNavigationSelection;

    public ShellViewModel ViewModel { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        Title = "AIUsage";
        ShellNavigationView.DataContext = ViewModel;

        InitializeNavigationItems();
        SelectNavigationItem(ViewModel.SelectedSection);
        NavigateTo(ViewModel.SelectedSection);

        windowStateService = new WindowStateService(this, trayIconService);
        windowStateService.Attach();
    }

    private void ShellNavigationView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (suppressNavigationSelection)
        {
            return;
        }

        if (!TryResolveSection(args.SelectedItemContainer ?? args.SelectedItem, out var section))
        {
            return;
        }

        ViewModel.SelectSection(section);
        NavigateTo(section);
    }

    public void NavigateToSection(AppSectionId section)
    {
        ViewModel.SelectSection(section);
        SelectNavigationItem(section);
        NavigateTo(section);
    }

    private void InitializeNavigationItems()
    {
        ShellNavigationView.MenuItems.Clear();

        foreach (var item in ViewModel.NavigationItems)
        {
            if (item.Section == AppSectionId.Codex)
            {
                ShellNavigationView.MenuItems.Add(new NavigationViewItemHeader
                {
                    Content = "代理"
                });
            }

            if (item.Section == AppSectionId.Inbox)
            {
                ShellNavigationView.MenuItems.Add(new NavigationViewItemSeparator());
            }

            ShellNavigationView.MenuItems.Add(CreateNavigationViewItem(item));
        }
    }

    private static NavigationViewItem CreateNavigationViewItem(NavigationItemViewModel item)
    {
        var navigationItem = new NavigationViewItem
        {
            Content = item.Title,
            Tag = item.Section,
            DataContext = item,
            Icon = CreateNavigationIcon(item)
        };

        ToolTipService.SetToolTip(navigationItem, item.ToolTip);
        return navigationItem;
    }

    private static IconElement CreateNavigationIcon(NavigationItemViewModel item)
    {
        if (item.IconAssetPath is { Length: > 0 } assetPath)
        {
            return new ImageIcon
            {
                Source = CreateProviderIconSource(assetPath),
                Foreground = ResolveIconTintBrush(item.TintBrushKey)
            };
        }

        return new FontIcon
        {
            Glyph = item.IconGlyph,
            FontFamily = new FontFamily("Segoe Fluent Icons"),
            Foreground = ResolveIconTintBrush(item.TintBrushKey)
        };
    }

    private static Brush ResolveIconTintBrush(string tintBrushKey)
    {
        if (Application.Current.Resources.TryGetValue(tintBrushKey, out var resource) &&
            resource is Brush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }

    private static ImageSource CreateProviderIconSource(string assetPath)
    {
        var uri = new Uri($"ms-appx:///Assets/ProviderIcons/{assetPath}");
        return assetPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            ? new SvgImageSource(uri)
            : new BitmapImage(uri);
    }

    private void SelectNavigationItem(AppSectionId section)
    {
        suppressNavigationSelection = true;
        try
        {
            ShellNavigationView.SelectedItem = ShellNavigationView.MenuItems
                .OfType<NavigationViewItem>()
                .FirstOrDefault(item => item.Tag is AppSectionId itemSection && itemSection == section);
        }
        finally
        {
            suppressNavigationSelection = false;
        }
    }

    private void NavigateTo(AppSectionId section)
    {
        if (ContentFrame.Tag is AppSectionId currentSection && currentSection == section)
        {
            return;
        }

        ContentFrame.Tag = section;
        ContentFrame.Navigate(section switch
        {
            AppSectionId.Dashboard => typeof(DashboardPage),
            AppSectionId.Subscriptions => typeof(SubscriptionsPage),
            AppSectionId.CpaGateway => typeof(CpaGatewayPage),
            AppSectionId.ApiProviders => typeof(ApiProvidersPage),
            AppSectionId.Claude => typeof(ClaudeHubPage),
            AppSectionId.Codex => typeof(CodexProxyPage),
            AppSectionId.OpenCode => typeof(OpenCodeProxyPage),
            AppSectionId.UsageStats => typeof(UsageStatsPage),
            AppSectionId.CallAnalytics => typeof(CallAnalyticsPage),
            AppSectionId.Inbox => typeof(InboxPage),
            AppSectionId.Settings => typeof(SettingsPage),
            _ => typeof(DashboardPage)
        }, section);
    }

    private static bool TryResolveSection(object? selectedItem, out AppSectionId section)
    {
        switch (selectedItem)
        {
            case NavigationViewItem { Tag: AppSectionId itemSection }:
                section = itemSection;
                return true;
            case NavigationItemViewModel item:
                section = item.Section;
                return true;
            default:
                section = AppSectionId.Dashboard;
                return false;
        }
    }
}
