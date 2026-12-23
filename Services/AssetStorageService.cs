using System.Text;

namespace Giorgio.Services;

/// <summary>
/// Kopie plików SVG i obrazków należące do aplikacji. Konfiguracja przechowuje same nazwy plików,
/// dzięki czemu przeniesienie oryginału nie psuje widgeta.
/// </summary>
public sealed class AssetStorageService(AppPaths paths, Logger logger)
{
    public static IReadOnlyList<string> SupportedImageExtensions { get; } =
        [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    /// <returns>Nazwa pliku w magazynie kształtów.</returns>
    public string ImportShape(string sourceFile) => Import(sourceFile, paths.ShapesDirectory, [".svg"]);

    /// <returns>Nazwa pliku w magazynie obrazków.</returns>
    public string ImportImage(string sourceFile) => Import(sourceFile, paths.ImagesDirectory, SupportedImageExtensions);

    /// <summary>Zapisuje SVG wygenerowane przez kreator kształtów.</summary>
    /// <returns>Nazwa pliku w magazynie kształtów.</returns>
    public string SaveShape(string svgContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svgContent);
        return Store(paths.ShapesDirectory, ".svg",
            target => File.WriteAllText(target, svgContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)));
    }

    /// <summary>Zapisuje obrazek dołączony do aplikacji.</summary>
    /// <returns>Nazwa pliku w magazynie obrazków.</returns>
    /// <param name="extension">Rozszerzenie z kropką.</param>
    public string SaveImage(Stream image, string extension) => Store(paths.ImagesDirectory, extension, target =>
    {
        using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        image.CopyTo(destination);
    });

    /// <returns>Pełna ścieżka albo null, gdy nazwa jest pusta, niepoprawna lub plik nie istnieje.</returns>
    public string? FindShape(string? fileName) => Find(paths.ShapesDirectory, fileName);

    /// <inheritdoc cref="FindShape"/>
    public string? FindImage(string? fileName) => Find(paths.ImagesDirectory, fileName);

    public void DeleteShape(string? fileName) => Delete(FindShape(fileName));

    public void DeleteImage(string? fileName) => Delete(FindImage(fileName));

    // --- Pokazy slajdów z zaimportowanych layoutów ---

    /// <returns>Pełna ścieżka nowego, pustego folderu.</returns>
    public string CreateSlidesDirectory() =>
        Directory.CreateDirectory(Path.Combine(paths.SlidesDirectory, Guid.NewGuid().ToString("N"))).FullName;

    public void SaveSlide(string folder, Stream image, string extension, DateTime changedUtc)
    {
        var name = Store(folder, extension, target =>
        {
            using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            image.CopyTo(destination);
        });
        File.SetLastWriteTimeUtc(Path.Combine(folder, name), changedUtc);
    }

    /// <summary>Czy folder utworzyła aplikacja; foldery użytkownika nie są nasze i nie wolno ich usuwać.</summary>
    public bool IsSlidesDirectory(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && string.Equals(Path.GetDirectoryName(folder), paths.SlidesDirectory, StringComparison.OrdinalIgnoreCase)
        && Guid.TryParseExact(Path.GetFileName(folder), "N", out _);

    /// <summary>Usuwa folder, o ile utworzyła go aplikacja.</summary>
    public void DeleteSlides(string? folder)
    {
        if (!IsSlidesDirectory(folder) || !Directory.Exists(folder))
            return;
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Warning($"Nie udało się usunąć folderu {folder}.", ex);
        }
    }

    private static string Import(string sourceFile, string directory, IReadOnlyList<string> allowedExtensions)
    {
        var extension = Path.GetExtension(sourceFile).ToLowerInvariant();
        if (!allowedExtensions.Contains(extension))
        {
            throw new NotSupportedException(
                $"Nieobsługiwany typ pliku „{extension}”. Dozwolone: {string.Join(", ", allowedExtensions)}.");
        }

        return Store(directory, extension, target =>
        {
            // Kopiujemy samą treść: File.Copy przeniósłby też atrybut „tylko do odczytu”, blokując późniejsze usunięcie.
            using var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(destination);
        });
    }

    private static string Store(string directory, string extension, Action<string> writeTo)
    {
        Directory.CreateDirectory(directory);
        var fileName = Guid.NewGuid().ToString("N") + extension;
        var target = Path.Combine(directory, fileName);
        try
        {
            writeTo(target);
        }
        catch
        {
            // Nie zostawiamy uciętego pliku; ważniejszy jest pierwotny wyjątek.
            try { File.Delete(target); } catch (IOException) { }
            throw;
        }

        return fileName;
    }

    private static string? Find(string directory, string? fileName)
    {
        // Nazwa pochodzi z edytowalnego pliku JSON, więc nie może wskazywać poza magazyn.
        if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName)
            return null;

        var fullPath = Path.Combine(directory, fileName);
        return File.Exists(fullPath) ? fullPath : null;
    }

    private void Delete(string? fullPath)
    {
        if (fullPath is null)
            return;

        try
        {
            File.Delete(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Warning($"Nie udało się usunąć pliku {fullPath}.", ex);
        }
    }
}
