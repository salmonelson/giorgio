using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Giorgio.Interop;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.Views;

/// <summary>Krótko widoczna ramka wskazująca położenie widgeta. Kliknięcia przechodzą przez nią.</summary>
public partial class HighlightWindow : Window
{
    private const int MarginPx = 10;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(1.5);
    private static HighlightWindow? s_current;

    private HighlightWindow() => InitializeComponent();

    /// <param name="target">Wskazywany obszar w pikselach fizycznych.</param>
    public static void Flash(PixelRect target)
    {
        s_current?.Close();
        var window = s_current = new HighlightWindow();
        window.Closed += (_, _) =>
        {
            if (s_current == window)
                s_current = null;
        };

        var handle = new WindowInteropHelper(window).EnsureHandle();
        User32.SetWindowLongPtr(handle, User32.GwlExStyle, User32.GetWindowLongPtr(handle, User32.GwlExStyle)
            | User32.WsExTransparent | User32.WsExToolWindow | User32.WsExNoActivate);

        var rect = target.Inflate(MarginPx);
        WindowPositioner.SetRect(handle, rect);
        window.Show();
        WindowPositioner.SetRect(handle, rect);

        var timer = new DispatcherTimer { Interval = Lifetime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            window.Close();
        };
        timer.Start();
    }
}
