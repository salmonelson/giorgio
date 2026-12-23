using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Giorgio.Services;

/// <summary>Jedyne miejsce w aplikacji, które używa Windows Forms.</summary>
public sealed class TrayIconService : IDisposable
{
    private const int MaxTooltipTimeMs = 5000;

    private readonly Dispatcher _dispatcher;
    private readonly Drawing.Icon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.NotifyIcon _notifyIcon;

    public TrayIconService(Dispatcher dispatcher, Func<bool> isLayoutUnlocked, Func<bool> areWidgetsHidden)
    {
        _dispatcher = dispatcher;

        var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
        using (resource.Stream)
            _icon = new Drawing.Icon(resource.Stream, Forms.SystemInformation.SmallIconSize);

        var openItem = new Forms.ToolStripMenuItem("Otwórz menedżer layoutu");
        openItem.Font = new Drawing.Font(openItem.Font, Drawing.FontStyle.Bold);
        openItem.Click += (_, _) => Raise(OpenLayoutManagerRequested);

        var newWidgetItem = new Forms.ToolStripMenuItem("Nowy widget");
        newWidgetItem.Click += (_, _) => Raise(NewWidgetRequested);

        var lockItem = new Forms.ToolStripMenuItem();
        lockItem.Click += (_, _) => Raise(ToggleLockRequested);

        var refreshItem = new Forms.ToolStripMenuItem("Odśwież układ ekranów");
        refreshItem.Click += (_, _) => Raise(RefreshMonitorsRequested);

        var visibilityItem = new Forms.ToolStripMenuItem();
        visibilityItem.Click += (_, _) => Raise(ToggleVisibilityRequested);

        var exitItem = new Forms.ToolStripMenuItem("Zamknij");
        exitItem.Click += (_, _) => Raise(ExitRequested);

        _menu = new Forms.ContextMenuStrip();
        _menu.Items.AddRange([openItem, newWidgetItem, lockItem, refreshItem, visibilityItem, new Forms.ToolStripSeparator(), exitItem]);

        void UpdateTexts()
        {
            lockItem.Text = isLayoutUnlocked() ? "Zablokuj pozycje" : "Odblokuj pozycje";
            visibilityItem.Text = areWidgetsHidden() ? "Pokaż wszystkie widgety" : "Ukryj wszystkie widgety";
        }

        UpdateTexts();
        _menu.Opening += (_, _) => UpdateTexts();

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "Giorgio",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                Raise(OpenLayoutManagerRequested);
        };
    }

    public event Action? OpenLayoutManagerRequested;
    public event Action? NewWidgetRequested;
    public event Action? ToggleLockRequested;
    public event Action? RefreshMonitorsRequested;
    public event Action? ToggleVisibilityRequested;
    public event Action? ExitRequested;

    public void ShowWarning(string message) =>
        _notifyIcon.ShowBalloonTip(MaxTooltipTimeMs, "Giorgio", message, Forms.ToolTipIcon.Warning);

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }

    // Przejście przez Dispatcher sprawia, że wyjątki trafiają do obsługi błędów WPF,
    // a nie do okna dialogowego Windows Forms.
    private void Raise(Action? handler)
    {
        if (handler is not null)
            _dispatcher.BeginInvoke(handler);
    }
}
