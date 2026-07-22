using System.Drawing;
using System.Windows.Forms;

namespace AIUsage.Windows.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon notifyIcon;

    public event Action? RestoreRequested;
    public event Action? DashboardRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        notifyIcon = new NotifyIcon
        {
            Text = "AIUsage",
            Icon = SystemIcons.Application,
            Visible = false,
            ContextMenuStrip = new ContextMenuStrip()
        };

        notifyIcon.DoubleClick += (_, _) => RestoreRequested?.Invoke();
        notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                RestoreRequested?.Invoke();
            }
        };

        notifyIcon.ContextMenuStrip.Items.Add("Show main window", null, (_, _) => RestoreRequested?.Invoke());
        notifyIcon.ContextMenuStrip.Items.Add("Dashboard", null, (_, _) => DashboardRequested?.Invoke());
        notifyIcon.ContextMenuStrip.Items.Add("Settings", null, (_, _) => SettingsRequested?.Invoke());
        notifyIcon.ContextMenuStrip.Items.Add(new ToolStripSeparator());
        notifyIcon.ContextMenuStrip.Items.Add("Quit", null, (_, _) => ExitRequested?.Invoke());
    }

    public void Show() => notifyIcon.Visible = true;

    public void Hide() => notifyIcon.Visible = false;

    public void Dispose()
    {
        notifyIcon.Visible = false;
        notifyIcon.Dispose();
    }
}
