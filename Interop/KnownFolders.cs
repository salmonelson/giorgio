using System.IO;
using System.Runtime.InteropServices;

namespace Giorgio.Interop;

internal static class KnownFolders
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>Folder pobranych plików, także gdy użytkownik przeniósł go na inny dysk.</summary>
    public static string GetDownloads()
    {
        // .NET nie ma go w Environment.SpecialFolder.
        var result = SHGetKnownFolderPath(Downloads, 0, IntPtr.Zero, out var path);
        try
        {
            return result == 0 && Marshal.PtrToStringUni(path) is { } folder
                ? folder
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, IntPtr token, out IntPtr path);
}
