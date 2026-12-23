using System.Runtime.InteropServices;

namespace Giorgio.Interop;

internal static class User32
{
    /// <summary>ASFW_ANY: dowolny proces może przejąć pierwszy plan.</summary>
    public const int AsfwAny = -1;

    public const int WmSettingChange = 0x001A;
    public const int WmWindowPosChanging = 0x0046;
    public const int WmDisplayChange = 0x007E;
    public const int WmSetCursor = 0x0020;
    public const int WmMouseMove = 0x0200;
    public const int WmLeftButtonDown = 0x0201;
    public const int WmLeftButtonUp = 0x0202;
    public const int WmLeftButtonDoubleClick = 0x0203;
    public const int WmCaptureChanged = 0x0215;
    public const int WmDpiChanged = 0x02E0;
    public const int WmHotKey = 0x0312;

    /// <summary>wParam WM_SETTINGCHANGE po zmianie obszaru roboczego (np. przesunięciu paska zadań).</summary>
    public const int SpiSetWorkArea = 0x002F;

    /// <summary>wParam WM_SETTINGCHANGE po zmianie tapety.</summary>
    public const int SpiSetDeskWallpaper = 0x0014;

    public const int WsPopup = unchecked((int)0x80000000);
    public const int WsExToolWindow = 0x00000080;
    public const int WsExTransparent = 0x00000020;
    public const int WsExLayered = 0x00080000;
    public const int WsExNoActivate = 0x08000000;
    public const int GwlExStyle = -20;

    /// <summary>Identyfikatory kursorów systemowych dla <see cref="LoadCursor"/>.</summary>
    public static readonly IntPtr CursorSizeAll = 32646;
    public static readonly IntPtr CursorHand = 32649;

    public const uint SwpNoSize = 0x0001;
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;
    public const uint SwpNoOwnerZOrder = 0x0200;

    public static readonly IntPtr HwndBottom = 1;
    public static readonly IntPtr HwndTopmost = -1;
    public static readonly IntPtr HwndNoTopmost = -2;

    public const uint MonitorInfoPrimary = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    /// <summary>Struktura WINDOWPOS przekazywana z WM_WINDOWPOSCHANGING.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPos
    {
        public IntPtr Window;
        public IntPtr InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    public delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(
        IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    public static extern IntPtr SetCapture(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(Point point);

    /// <summary>Każe oknu narysować się w podanym kontekście, także gdy zasłaniają je inne.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    public static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    public static extern IntPtr SetCursor(IntPtr cursor);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern nint SetWindowLongPtr(IntPtr window, int index, nint value);
}
