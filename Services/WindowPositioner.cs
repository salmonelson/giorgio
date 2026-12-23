using System.ComponentModel;
using Giorgio.Interop;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Ustawia okna w pikselach fizycznych, z pominięciem Window.Left/Top zawodnych przy mieszanym DPI.</summary>
public static class WindowPositioner
{
    private const uint Flags = User32.SwpNoActivate | User32.SwpNoZOrder | User32.SwpNoOwnerZOrder;

    /// <exception cref="Win32Exception">Okno nie istnieje lub system odrzucił zmianę.</exception>
    public static void SetRect(IntPtr window, PixelRect rect)
    {
        Apply(window, rect);

        // Przejście na ekran o innym DPI wywołuje w trakcie SetWindowPos komunikat WM_DPICHANGED,
        // po którym WPF sam zmienia rozmiar okna. Drugie wywołanie odbywa się już w docelowym DPI.
        if (GetRect(window) != rect)
            Apply(window, rect);
    }

    /// <exception cref="Win32Exception">Okno nie istnieje.</exception>
    public static PixelRect GetRect(IntPtr window)
    {
        if (!User32.GetWindowRect(window, out var rect))
            throw new Win32Exception();
        return new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private static void Apply(IntPtr window, PixelRect rect)
    {
        if (!User32.SetWindowPos(window, IntPtr.Zero, rect.Left, rect.Top, rect.Width, rect.Height, Flags))
            throw new Win32Exception();
    }
}
