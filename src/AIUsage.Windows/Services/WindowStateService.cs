using AIUsage.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace AIUsage.Windows.Services;

public sealed class WindowStateService
{
    private readonly Window window;
    private readonly TrayIconService trayIconService;
    private readonly DispatcherQueue dispatcherQueue;
    private AppWindow? appWindow;

    public WindowStateService(Window window, TrayIconService trayIconService)
    {
        this.window = window;
        this.trayIconService = trayIconService;
        dispatcherQueue = DispatcherQueue.GetForCurrentThread() ?? throw new InvalidOperationException("Dispatcher queue unavailable.");
    }

    public void Attach()
    {
        trayIconService.RestoreRequested += Restore;
        trayIconService.DashboardRequested += ShowDashboard;
        trayIconService.SettingsRequested += ShowSettings;
        trayIconService.ExitRequested += Exit;
        trayIconService.Show();

        var hwnd = WindowNative.GetWindowHandle(window);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Closing += AppWindow_Closing;
    }

    public void Show()
    {
        window.Activate();
        trayIconService.Show();
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        dispatcherQueue.TryEnqueue(() =>
        {
            appWindow?.Hide();
            trayIconService.Show();
        });
    }

    private void Restore()
    {
        dispatcherQueue.TryEnqueue(() =>
        {
            appWindow?.Show();
            window.Activate();
            trayIconService.Show();
        });
    }

    private void ShowDashboard() => ShowSection(AppSectionId.Dashboard);

    private void ShowSettings() => ShowSection(AppSectionId.Settings);

    private void ShowSection(AppSectionId section)
    {
        dispatcherQueue.TryEnqueue(() =>
        {
            appWindow?.Show();
            window.Activate();
            trayIconService.Show();

            if (window is MainWindow mainWindow)
            {
                mainWindow.NavigateToSection(section);
            }
        });
    }

    private void Exit()
    {
        trayIconService.Hide();
        Environment.Exit(0);
    }
}
