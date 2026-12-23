using System.Security.Cryptography;
using System.Text;

namespace Giorgio.Services;

/// <summary>Wszystkie ścieżki danych aplikacji w jednym miejscu.</summary>
public sealed class AppPaths(string rootDirectory)
{
    public string Root { get; } = rootDirectory;
    public string ConfigFile { get; } = Path.Combine(rootDirectory, "config.json");
    public string CalendarFile { get; } = Path.Combine(rootDirectory, "calendar.json");
    public string GoogleFile { get; } = Path.Combine(rootDirectory, "google.json");
    public string LogFile { get; } = Path.Combine(rootDirectory, "logs", "app.log");
    public string ShapesDirectory { get; } = Path.Combine(rootDirectory, "assets", "shapes");
    public string ImagesDirectory { get; } = Path.Combine(rootDirectory, "assets", "images");

    /// <summary>Obrazki pokazów slajdów z zaimportowanych layoutów, każdy pokaz w osobnym folderze.</summary>
    public string SlidesDirectory { get; } = Path.Combine(rootDirectory, "assets", "slides");

    /// <summary>Zmienna środowiskowa wskazująca inny katalog danych, np. do testów obok zwykłej instancji.</summary>
    public const string DataDirectoryVariable = "GIORGIO_DATA_DIR";

    /// <summary>Odróżnia instancje o różnych katalogach danych; pusty dla katalogu domyślnego.</summary>
    public string InstanceKey { get; private init; } = "";

    public static AppPaths ForCurrentUser()
    {
        var custom = Environment.GetEnvironmentVariable(DataDirectoryVariable);
        if (string.IsNullOrWhiteSpace(custom))
        {
            return new AppPaths(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopWidgets"));
        }

        var root = Path.GetFullPath(custom);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
        return new AppPaths(root) { InstanceKey = "." + Convert.ToHexString(hash, 0, 8) };
    }
}
