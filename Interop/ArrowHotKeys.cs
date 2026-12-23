using System.Runtime.InteropServices;

namespace Giorgio.Interop;

/// <summary>Tymczasowe przechwytywanie strzałek (także z Shift) bez przejmowania fokusu.</summary>
internal static class ArrowHotKeys
{
    private const uint ModShift = 0x0004;

    private static readonly (uint Key, int X, int Y)[] Arrows =
        [(0x25, -1, 0), (0x26, 0, -1), (0x27, 1, 0), (0x28, 0, 1)];

    /// <summary>Klawisz zajęty już przez inny program zostaje pominięty.</summary>
    public static void Register(IntPtr window)
    {
        for (var i = 0; i < Arrows.Length; i++)
        {
            RegisterHotKey(window, i + 1, 0, Arrows[i].Key);
            RegisterHotKey(window, i + 1 + Arrows.Length, ModShift, Arrows[i].Key);
        }
    }

    public static void Unregister(IntPtr window)
    {
        for (var id = 1; id <= Arrows.Length * 2; id++)
            UnregisterHotKey(window, id);
    }

    /// <param name="hotKeyId">Parametr wParam komunikatu WM_HOTKEY.</param>
    public static (int X, int Y, bool IsLarge)? Decode(IntPtr hotKeyId)
    {
        var index = (int)hotKeyId - 1;
        if (index < 0 || index >= Arrows.Length * 2)
            return null;
        var arrow = Arrows[index % Arrows.Length];
        return (arrow.X, arrow.Y, index >= Arrows.Length);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
