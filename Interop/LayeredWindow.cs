using System.ComponentModel;
using System.Runtime.InteropServices;
using Giorgio.Models;

namespace Giorgio.Interop;

/// <summary>
/// Okno z gotowym obrazem i przezroczystością dla każdego piksela. Obraz przechowuje system, więc aplikacja
/// niczego nie odrysowuje i nie zużywa procesora. Piksele całkiem przezroczyste przepuszczają kliknięcia.
/// Tworzyć i używać w wątku UI, którego pętla komunikatów je obsługuje.
/// </summary>
internal class LayeredWindow : IDisposable
{
    private const string ClassName = "GiorgioLayeredWindow";
    private const uint ClassDoubleClicks = 0x0008;
    private const uint UlwAlpha = 0x2;
    private const byte AcSrcAlpha = 0x1;
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;

    // Pole chroni delegata przed usunięciem przez GC, dopóki system trzyma jego adres.
    private static readonly WindowProc ClassProc = OnMessage;
    private static readonly Dictionary<IntPtr, LayeredWindow> Windows = [];
    private static bool s_isClassRegistered;

    private readonly DesktopZOrder _zOrder;
    private bool _isClickThrough;

    protected LayeredWindow(string title)
    {
        RegisterClass();
        Handle = CreateWindowEx(
            User32.WsExLayered | User32.WsExToolWindow | User32.WsExNoActivate, ClassName, title, User32.WsPopup,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (Handle == IntPtr.Zero)
            throw new Win32Exception();
        _zOrder = new DesktopZOrder(Handle);
        Windows.Add(Handle, this);
    }

    public IntPtr Handle { get; private set; }
    public bool IsVisible { get; private set; }

    /// <summary>Przepuszcza wszystkie kliknięcia, także w nieprzezroczystych miejscach.</summary>
    public bool IsClickThrough
    {
        get => _isClickThrough;
        set
        {
            if (value == _isClickThrough)
                return;
            _isClickThrough = value;
            var style = User32.GetWindowLongPtr(Handle, User32.GwlExStyle);
            User32.SetWindowLongPtr(Handle, User32.GwlExStyle,
                value ? style | User32.WsExTransparent : style & ~User32.WsExTransparent);
        }
    }

    public bool RestoreZOrder() => _zOrder.Restore();

    public void Hide()
    {
        IsVisible = false;
        ShowWindow(Handle, SwHide);
    }

    public void Dispose()
    {
        if (Handle == IntPtr.Zero)
            return;
        IsVisible = false;
        Windows.Remove(Handle);
        DestroyWindow(Handle);
        Handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    /// <param name="pixels">Obraz Pbgra32 o rozmiarze <paramref name="rect"/>.</param>
    /// <exception cref="Win32Exception">System odrzucił obraz.</exception>
    protected void Draw(PixelRect rect, byte[] pixels, double opacity)
    {
        var screen = Gdi32.GetDC(IntPtr.Zero);
        var memory = Gdi32.CreateCompatibleDC(screen);
        var header = new Gdi32.BitmapInfoHeader
        {
            Size = Marshal.SizeOf<Gdi32.BitmapInfoHeader>(), Width = rect.Width, Height = -rect.Height, Planes = 1, BitCount = 32
        };
        var bitmap = Gdi32.CreateDIBSection(memory, ref header, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (bitmap == IntPtr.Zero)
                throw new Win32Exception();
            Marshal.Copy(pixels, 0, bits, rect.Width * rect.Height * 4);
            var previous = Gdi32.SelectObject(memory, bitmap);
            var position = new User32.Point { X = rect.Left, Y = rect.Top };
            var size = new User32.Point { X = rect.Width, Y = rect.Height };
            var source = new User32.Point();
            var blend = CreateBlend(opacity);
            var isDrawn = UpdateLayeredWindow(
                Handle, screen, ref position, ref size, memory, ref source, 0, ref blend, UlwAlpha);
            var error = Marshal.GetLastWin32Error();
            Gdi32.SelectObject(memory, previous);
            if (!isDrawn)
                throw new Win32Exception(error);
        }
        finally
        {
            Gdi32.DeleteObject(bitmap);
            Gdi32.DeleteDC(memory);
            Gdi32.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Zmienia krycie bez ponownego przekazywania obrazu.</summary>
    protected void SetOpacity(double opacity)
    {
        var blend = CreateBlend(opacity);
        UpdateLayeredWindowOpacity(Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, UlwAlpha);
    }

    protected void ShowWithoutActivating()
    {
        if (IsVisible)
            return;
        IsVisible = true;
        ShowWindow(Handle, SwShowNoActivate);
        RestoreZOrder();
    }

    /// <returns>True, gdy komunikat został obsłużony.</returns>
    protected virtual bool HandleMessage(uint message, IntPtr wParam, IntPtr lParam) => false;

    private static Blend CreateBlend(double opacity) => new()
    {
        ConstantAlpha = (byte)Math.Clamp(Math.Round(opacity * 255), 0, 255), AlphaFormat = AcSrcAlpha
    };

    private static void RegisterClass()
    {
        if (s_isClassRegistered)
            return;
        var info = new WindowClass { Style = ClassDoubleClicks, Procedure = ClassProc, ClassName = ClassName };
        if (RegisterClass(ref info) == 0)
            throw new Win32Exception();
        s_isClassRegistered = true;
    }

    private static IntPtr OnMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Windows.TryGetValue(handle, out var window))
        {
            if (message == User32.WmWindowPosChanging)
                window._zOrder.OnPositionChanging(lParam);
            else if (window.HandleMessage(message, wParam, lParam))
                return IntPtr.Zero;
        }

        return DefWindowProc(handle, message, wParam, lParam);
    }

    private delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public WindowProc Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend
    {
        public byte Operation;
        public byte Flags;
        public byte ConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegisterClassW")]
    private static extern ushort RegisterClass(ref WindowClass info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateWindowExW")]
    private static extern IntPtr CreateWindowEx(
        int extendedStyle, string className, string title, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(
        IntPtr window, IntPtr screen, ref User32.Point position, ref User32.Point size, IntPtr source,
        ref User32.Point sourcePosition, uint colorKey, ref Blend blend, uint flags);

    [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindowOpacity(
        IntPtr window, IntPtr screen, IntPtr position, IntPtr size, IntPtr source,
        IntPtr sourcePosition, uint colorKey, ref Blend blend, uint flags);
}
