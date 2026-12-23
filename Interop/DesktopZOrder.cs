using System.Runtime.InteropServices;

namespace Giorgio.Interop;

/// <summary>Utrzymuje okno tuż nad ikonami pulpitu, także po „Pokaż pulpit”.</summary>
internal sealed class DesktopZOrder(IntPtr window)
{
    private bool _isRaising;

    /// <summary>Ustawia okno na właściwym miejscu, jeśli system zmienił kolejność okien.</summary>
    /// <returns>False, gdy okno już na nim było.</returns>
    public bool Restore()
    {
        var slot = DesktopWindow.FindSlot(window);
        if (slot == DesktopSlot.InPlace)
            return false;

        if (!slot.IsRaiseNeeded)
        {
            SetZOrder(slot.InsertAfter ?? IntPtr.Zero);
            // Gdy pulpit jest aktywny, system potrafi zignorować wstawienie okna ponad niego.
            if (DesktopWindow.FindSlot(window) is { } afterInsert
                && (afterInsert == DesktopSlot.InPlace || afterInsert.InsertAfter == User32.HwndBottom))
                return true;
        }

        // System nie pozwala procesowi w tle po prostu przejść na wierzch (HWND_TOP bywa ignorowane).
        // Chwilowe „zawsze na wierzchu” działa, a po zdjęciu tej cechy okno zostaje nad ikonami.
        _isRaising = true;
        SetZOrder(User32.HwndTopmost);
        SetZOrder(User32.HwndNoTopmost);
        _isRaising = false;

        // Podniesione okno mogło wyprzedzić zwykłe okno leżące nad pulpitem; w dół system przesuwa je bez oporu.
        if (DesktopWindow.FindSlot(window) is { IsRaiseNeeded: false, InsertAfter: { } insertAfter })
            SetZOrder(insertAfter);
        return true;
    }

    /// <summary>Obsługa WM_WINDOWPOSCHANGING: nie pozwala przenieść okna w inne miejsce kolejności.</summary>
    public void OnPositionChanging(IntPtr lParam)
    {
        if (_isRaising)
            return;

        var position = Marshal.PtrToStructure<User32.WindowPos>(lParam);
        if (DesktopWindow.FindSlot(window).InsertAfter is { } insertAfter)
        {
            position.InsertAfter = insertAfter;
            position.Flags &= ~User32.SwpNoZOrder;
        }
        else
        {
            position.Flags |= User32.SwpNoZOrder;
        }

        Marshal.StructureToPtr(position, lParam, fDeleteOld: false);
    }

    private void SetZOrder(IntPtr insertAfter) => User32.SetWindowPos(window, insertAfter, 0, 0, 0, 0,
        User32.SwpNoMove | User32.SwpNoSize | User32.SwpNoActivate | User32.SwpNoOwnerZOrder);
}
