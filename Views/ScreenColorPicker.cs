using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Giorgio.Interop;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.Views;

/// <summary>
/// Pobiera kolor z dowolnego miejsca na ekranach. Na ten czas chowa okna aplikacji,
/// żeby nie zasłaniały tapety i innych programów.
/// </summary>
public static class ScreenColorPicker
{
    /// <summary>Tyle trwa animacja chowania okien; wcześniejszy zrzut zawierałby ich resztki.</summary>
    private static readonly TimeSpan HideDelay = TimeSpan.FromMilliseconds(300);

    private static bool s_isPicking;

    /// <returns>Null, gdy użytkownik zrezygnował.</returns>
    public static async Task<Color?> PickAsync()
    {
        if (s_isPicking)
            return null;

        s_isPicking = true;
        var active = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        var hidden = Application.Current.Windows.OfType<Window>()
            .Where(window => window is WidgetEditorWindow or LayoutManagerWindow && window.IsVisible).ToList();
        try
        {
            hidden.ForEach(window => window.Hide());
            await Task.Delay(HideDelay);
            return await PickFromCaptureAsync();
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show($"Nie udało się pobrać koloru z ekranu.\n\n{ex.Message}", "Giorgio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        finally
        {
            s_isPicking = false;
            // W międzyczasie aplikacja mogła zostać zamknięta z menu zasobnika.
            foreach (var window in hidden.Where(window => PresentationSource.FromVisual(window) is not null))
                window.Show();
            active?.Activate();
        }
    }

    private static async Task<Color?> PickFromCaptureAsync()
    {
        var monitors = ReadMonitorBounds();
        var left = monitors.Min(monitor => monitor.Left);
        var top = monitors.Min(monitor => monitor.Top);
        var capture = ScreenCapture.Take(new PixelRect(
            left, top, monitors.Max(monitor => monitor.Right) - left, monitors.Max(monitor => monitor.Bottom) - top));

        var result = new TaskCompletionSource<Color?>();
        // Osobne okno na każdy ekran, bo jedno wspólne byłoby skalowane według DPI tylko jednego z nich.
        var overlays = monitors.ConvertAll(monitor => new ScreenColorPickerWindow(capture, monitor));
        foreach (var overlay in overlays)
        {
            overlay.Completed += (_, color) => result.TrySetResult(color);
            overlay.Moved += (_, _) => overlays.ForEach(other => other.UpdateMagnifier());
        }

        try
        {
            overlays.ForEach(overlay => overlay.ShowOverlay());
            overlays[0].Activate();
            return await result.Task;
        }
        finally
        {
            overlays.ForEach(overlay => overlay.Close());
        }
    }

    private static List<PixelRect> ReadMonitorBounds()
    {
        var monitors = new List<PixelRect>();
        User32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new User32.MonitorInfoEx { Size = System.Runtime.InteropServices.Marshal.SizeOf<User32.MonitorInfoEx>() };
            if (User32.GetMonitorInfo(handle, ref info))
            {
                var bounds = info.Monitor;
                monitors.Add(new PixelRect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
            }

            return true;
        }, IntPtr.Zero);
        return monitors.Count > 0 ? monitors : throw new Win32Exception();
    }
}
