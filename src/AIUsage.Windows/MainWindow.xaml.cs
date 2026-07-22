using AIUsage.Core.Models;
using AIUsage.Windows.Services;
using AIUsage.Windows.ViewModels;
using AIUsage.Windows.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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
            Icon = new FontIcon
            {
                Glyph = item.IconGlyph,
                FontFamily = new FontFamily("Segoe Fluent Icons")
            }
        };

        ToolTipService.SetToolTip(navigationItem, item.ToolTip);
        return navigationItem;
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
            AppSectionId.Settings => typeof(SettingsPage),
            _ => typeof(FeaturePage)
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
