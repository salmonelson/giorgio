using System.Runtime.InteropServices;

namespace Giorgio.Interop;

internal static class Shcore
{
    public const int MdtEffectiveDpi = 0;

    /// <returns>HRESULT; 0 oznacza powodzenie.</returns>
    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
}
