using System.Runtime.InteropServices;

namespace Giorgio.Interop;

/// <summary>Gdzie w kolejności okien powinien trafić widget.</summary>
/// <param name="InsertAfter">Okno, za którym trzeba go wstawić; null, gdy nie ma takiego.</param>
/// <param name="IsRaiseNeeded">Ikony są nad wszystkimi zwykłymi oknami, więc widget trzeba wynieść jeszcze wyżej.</param>
internal readonly record struct DesktopSlot(IntPtr? InsertAfter, bool IsRaiseNeeded)
{
    public static DesktopSlot InPlace => default;
}

/// <summary>Ustala miejsce tuż nad ikonami pulpitu w kolejności okien.</summary>
internal static class DesktopWindow
{
    private const uint GwHwndPrev = 3;
    private const long WsExTopmost = 0x8;

    /// <summary>Okna z siatką: leżą nad ikonami, ale pod wszystkimi widgetami.</summary>
    private static readonly HashSet<IntPtr> Underlays = [];

    public static void AddUnderlay(IntPtr window) => Underlays.Add(window);

    public static void RemoveUnderlay(IntPtr window) => Underlays.Remove(window);

    /// <summary>
    /// Szuka miejsca bezpośrednio nad ikonami pulpitu.
    /// Samo HWND_BOTTOM nie wystarcza na każdym komputerze: zależnie od wersji Windows i tapety
    /// ikony należą do Progman albo do WorkerW, a „Pokaż pulpit” podnosi to okno nad wszystkie inne.
    /// </summary>
    public static DesktopSlot FindSlot(IntPtr widget)
    {
        var isUnderlay = Underlays.Contains(widget);
        var iconHost = FindIconHost();
        if (iconHost == IntPtr.Zero)
            return new DesktopSlot(User32.HwndBottom, IsRaiseNeeded: false);

        // Widgety leżące już nad ikonami zostają w swojej kolejności; ciągłe przekładanie powodowałoby migotanie.
        // Między nimi bywają ukryte okna pomocnicze systemu (np. IME), które niczego nie zasłaniają.
        var previous = GetWindow(iconHost, GwHwndPrev);
        while (previous != IntPtr.Zero && ((isUnderlay ? Underlays.Contains(previous) : IsGadget(previous)) || !IsWindowVisible(previous)))
        {
            if (previous == widget)
                return DesktopSlot.InPlace;
            previous = GetWindow(previous, GwHwndPrev);
        }

        var isDesktopRaised = previous == IntPtr.Zero || (GetExStyle(previous) & WsExTopmost) != 0;
        return isDesktopRaised ? new DesktopSlot(null, IsRaiseNeeded: true) : new DesktopSlot(previous, IsRaiseNeeded: false);
    }

    /// <returns>Lista z samymi ikonami pulpitu albo zero, gdy jej nie ma lub ikony są ukryte.</returns>
    public static IntPtr FindIconList()
    {
        // Zero jako okno nadrzędne oznaczałoby przeszukiwanie całego systemu.
        var host = FindIconHost();
        var view = host == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
        var list = view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        return list != IntPtr.Zero && IsWindowVisible(list) ? list : IntPtr.Zero;
    }

    /// <returns>Okno najwyższego poziomu z ikonami albo zero, gdy powłoka działa inaczej lub nie jest uruchomiona.</returns>
    private static IntPtr FindIconHost()
    {
        foreach (var className in (string[])["WorkerW", "Progman"])
        {
            var window = IntPtr.Zero;
            while ((window = FindWindowEx(IntPtr.Zero, window, className, null)) != IntPtr.Zero)
            {
                if (FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    return window;
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Nasz widget albo podobny dodatek innego programu, czyli okno, którego nie ma na pasku zadań.
    /// Obcych nie wyprzedzamy: program, który też pilnuje miejsca swoich okien, odpowiadałby na to bez końca.
    /// </summary>
    private static bool IsGadget(IntPtr window) =>
        (GetExStyle(window) & (User32.WsExToolWindow | WsExTopmost)) == User32.WsExToolWindow;

    private static long GetExStyle(IntPtr window) => User32.GetWindowLongPtr(window, User32.GwlExStyle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? title);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);
}
