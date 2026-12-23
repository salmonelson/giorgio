using Giorgio.Interop;

namespace Giorgio.Services;

/// <summary>
/// Zapisuje ścieżki tak, żeby na innym komputerze wskazywały ten sam rodzaj miejsca, np. {Documents}\faktury.
/// Przy okazji nazwa konta Windows nie trafia do pliku.
/// </summary>
public static class PortablePath
{
    private static readonly Lazy<IReadOnlyList<(string Token, string Path)>> Folders = new(ReadFolders);

    public static string Pack(string path)
    {
        var text = path.Trim().Trim('"');
        foreach (var (token, folder) in Folders.Value)
        {
            if (text.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (text.Length == folder.Length || text[folder.Length] is '\\' or '/'))
                return token + text[folder.Length..];
        }

        return text;
    }

    public static string Unpack(string path)
    {
        foreach (var (token, folder) in Folders.Value)
        {
            if (path.StartsWith(token, StringComparison.OrdinalIgnoreCase))
                return folder + path[token.Length..];
        }

        return path;
    }

    /// <summary>Ścieżka zaczyna się od folderu, który ma każdy użytkownik.</summary>
    public static bool IsPacked(string path) =>
        Folders.Value.Any(folder => path.StartsWith(folder.Token, StringComparison.OrdinalIgnoreCase));

    private static List<(string, string)> ReadFolders()
    {
        (string Name, string Path)[] folders =
        [
            ("Desktop", Get(Environment.SpecialFolder.DesktopDirectory)),
            ("Documents", Get(Environment.SpecialFolder.MyDocuments)),
            ("Downloads", KnownFolders.GetDownloads()),
            ("Music", Get(Environment.SpecialFolder.MyMusic)),
            ("Pictures", Get(Environment.SpecialFolder.MyPictures)),
            ("Videos", Get(Environment.SpecialFolder.MyVideos)),
            ("AppData", Get(Environment.SpecialFolder.ApplicationData)),
            ("LocalAppData", Get(Environment.SpecialFolder.LocalApplicationData)),
            ("ProgramFiles", Get(Environment.SpecialFolder.ProgramFiles)),
            ("ProgramFilesX86", Get(Environment.SpecialFolder.ProgramFilesX86)),
            ("CommonPrograms", Get(Environment.SpecialFolder.CommonPrograms)),
            ("Windows", Get(Environment.SpecialFolder.Windows)),
            ("UserProfile", Get(Environment.SpecialFolder.UserProfile))
        ];
        // Najdłuższe najpierw: Dokumenty leżą zwykle w folderze użytkownika, a czasem w OneDrive.
        return [.. folders.Where(folder => folder.Path.Length > 0).OrderByDescending(folder => folder.Path.Length)
            .Select(folder => ($"{{{folder.Name}}}", folder.Path.TrimEnd('\\')))];
    }

    private static string Get(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
}
