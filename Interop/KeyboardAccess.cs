namespace Giorgio.Interop;

/// <summary>
/// Pozwala pisać w oknie widgeta. Zwykle takie okno nie staje się aktywne, żeby kliknięcie
/// nie przerywało pracy w innej aplikacji, a bez aktywności nie dostaje klawiszy.
/// </summary>
internal sealed class KeyboardAccess(IntPtr window)
{
    private IntPtr _previousWindow;

    public void Begin()
    {
        var foreground = User32.GetForegroundWindow();
        if (foreground != window)
            _previousWindow = foreground;
        SetNoActivate(false);
        User32.SetForegroundWindow(window);
    }

    /// <param name="returnFocus">Oddaje klawiaturę oknu, które było aktywne przed pisaniem.</param>
    public void End(bool returnFocus)
    {
        SetNoActivate(true);
        // Gdy użytkownik sam przeszedł do innego okna, nie wolno mu go zmieniać.
        if (returnFocus && _previousWindow != IntPtr.Zero && User32.GetForegroundWindow() == window)
            User32.SetForegroundWindow(_previousWindow);
        _previousWindow = IntPtr.Zero;
    }

    private void SetNoActivate(bool isEnabled)
    {
        var style = User32.GetWindowLongPtr(window, User32.GwlExStyle);
        User32.SetWindowLongPtr(window, User32.GwlExStyle,
            isEnabled ? style | User32.WsExNoActivate : style & ~(nint)User32.WsExNoActivate);
    }
}
