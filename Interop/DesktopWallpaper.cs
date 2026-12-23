using System.Runtime.InteropServices;

namespace Giorgio.Interop;

/// <summary>Początek interfejsu IDesktopWallpaper; dalsze metody nie są potrzebne. Kolejność jest częścią kontraktu COM.</summary>
[ComImport]
[Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDesktopWallpaper
{
    void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

    [PreserveSig]
    int GetWallpaper(
        [MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] out string? wallpaper);

    void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitorId);
    void GetMonitorDevicePathCount(out uint count);

    [PreserveSig]
    int GetMonitorRect([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out User32.Rect rect);

    void SetBackgroundColor(uint color);
    void GetBackgroundColor(out uint color);
    void SetPosition(DesktopWallpaperPosition position);
    void GetPosition(out DesktopWallpaperPosition position);
}

/// <summary>DESKTOP_WALLPAPER_POSITION.</summary>
public enum DesktopWallpaperPosition
{
    Center,
    Tile,
    Stretch,
    Fit,
    Fill,
    Span
}

internal static class DesktopWallpaper
{
    private static readonly Guid ClassId = new("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD");

    public static IDesktopWallpaper Create() =>
        (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(ClassId, throwOnError: true)!)!;
}
