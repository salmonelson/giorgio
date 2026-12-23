using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Pliku nie da się zaimportować. Komunikat nadaje się do pokazania użytkownikowi.</summary>
public sealed class LayoutPackageException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Zapisuje layout z obrazkami i kształtami do jednego pliku i wczytuje go na innym komputerze.
/// Plik może pochodzić od obcej osoby, więc przy wczytywaniu niczemu w nim nie ufamy.
/// </summary>
public sealed class LayoutPackageService(AssetStorageService assets)
{
    public const string Extension = ".giorgio";

    private const string ManifestName = "layout.json";
    private const string ImagesFolder = "images/";
    private const string ShapesFolder = "shapes/";
    private const string SlidesFolder = "slides/";
    private const long MaxManifestBytes = 32 * 1024 * 1024;
    private const long MaxContentBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxEntries = 20_000;

    /// <summary>Poniżej tej różnicy ekrany uznajemy za takie same i niczego nie skalujemy.</summary>
    private const double SameSizeTolerance = 0.005;

    /// <summary>Obrazki ze wszystkich pokazów slajdów w layoucie. Czyta dyski, więc nie nadaje się do wątku UI.</summary>
    public static IReadOnlyList<FileInfo> FindSlides(IEnumerable<string> folders) =>
        [.. folders.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(ReadSlides)];

    public static IReadOnlyList<string> GetSlideFolders(LayoutProfile profile) =>
        [.. profile.Widgets.SelectMany(widget => widget.Elements).Where(element => element.Kind == ElementKind.Slideshow)
            .Select(element => element.Folder).Where(folder => !string.IsNullOrWhiteSpace(folder)).OfType<string>()];

    /// <summary>Wywoływać z wątku UI; sam zapis odbywa się w tle.</summary>
    /// <exception cref="IOException">Nie udało się odczytać obrazków albo zapisać pliku.</exception>
    public Task ExportAsync(LayoutProfile profile, MonitorLayout monitors, LayoutExportOptions options, string targetFile)
    {
        var package = CreatePackage(profile, monitors, options.IncludesNotes);
        return Task.Run(() =>
        {
            // Obok celu, bo tylko na tym samym dysku podmiana jest niepodzielna.
            var temporary = targetFile + ".tmp";
            try
            {
                using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
                    Write(archive, package, options.IncludesSlides);
                File.Move(temporary, targetFile, overwrite: true);
            }
            catch
            {
                // Ważniejszy jest pierwotny wyjątek.
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        });
    }

    /// <summary>Odczytuje sam opis layoutu; niczego jeszcze nie zapisuje.</summary>
    /// <exception cref="LayoutPackageException">Plik nie jest layoutem albo pochodzi z nowszej wersji.</exception>
    public static Task<LayoutPackage> ReadAsync(string file) => Task.Run(() => Guard(() =>
    {
        using var archive = ZipFile.OpenRead(file);
        var manifest = archive.GetEntry(ManifestName);
        if (manifest is null || manifest.Length > MaxManifestBytes || archive.Entries.Count > MaxEntries
            || archive.Entries.Sum(entry => entry.Length) > MaxContentBytes)
        {
            throw new LayoutPackageException("To nie jest plik z layoutem Giorgia.");
        }

        using var stream = manifest.Open();
        var node = JsonNode.Parse(stream) as JsonObject ?? throw new JsonException();
        // Przed odczytem reszty, bo nowsza wersja może mieć wartości, których ta nie zna.
        if (node[nameof(LayoutPackage.SchemaVersion)]?.GetValue<int>() > AppConfig.CurrentSchemaVersion)
            throw new LayoutPackageException("Ten layout zapisano w nowszej wersji Giorgia. Zaktualizuj program.");
        var package = node.Deserialize<LayoutPackage>(ConfigStore.JsonOptions) ?? throw new JsonException();
        package.Screens = [.. package.Screens.Select(screen => screen ?? new LayoutScreen(0, 0))];
        ConfigStore.Normalize(new AppConfig { Profiles = [package.Layout], ActiveProfileId = package.Layout.Id });
        foreach (var widget in package.Layout.Widgets)
            UnpackAction(widget.Action);
        return package;
    }));

    /// <summary>Programy, pliki i strony, które otworzą się po kliknięciu widgetów z tego layoutu.</summary>
    public static IReadOnlyList<string> GetLaunchTargets(LayoutPackage package) =>
        [.. package.Layout.Widgets.Select(widget => widget.Action)
            .Where(action => action is { Kind: ClickActionKind.OpenFile or ClickActionKind.OpenUri, Target.Length: > 0 })
            .Select(action => action.Target!).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Zapisuje obrazki i kształty u siebie i tworzy gotowy layout dla podanych ekranów.</summary>
    /// <exception cref="LayoutPackageException">Plik jest uszkodzony.</exception>
    /// <exception cref="IOException">Nie udało się zapisać plików.</exception>
    public Task<LayoutProfile> ImportAsync(string file, LayoutPackage package, MonitorLayout monitors) => Task.Run(() => Guard(() =>
    {
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var shapes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var slides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using (var archive = ZipFile.OpenRead(file))
                Extract(archive, images, shapes, slides);

            var layout = new LayoutProfile
            {
                Name = package.Layout.Name, IsGridEnabled = package.Layout.IsGridEnabled, GridSizeDip = package.Layout.GridSizeDip
            };
            layout.CopyWidgetsFrom(package.Layout.Widgets, package.Layout.Placements);
            foreach (var widget in layout.Widgets)
            {
                widget.Shape.SvgFileName = Rename(shapes, widget.Shape.SvgFileName);
                widget.Cutout.ImageFileName = Rename(images, widget.Cutout.ImageFileName);
                foreach (var element in widget.Elements)
                {
                    element.ImageFileName = Rename(images, element.ImageFileName);
                    element.Folder = UnpackSlideFolder(element.Folder, slides);
                }
            }

            foreach (var placement in layout.Placements)
                FitToScreen(placement, package.Screens, monitors);
            return layout;
        }
        catch
        {
            foreach (var name in images.Values)
                assets.DeleteImage(name);
            foreach (var name in shapes.Values)
                assets.DeleteShape(name);
            foreach (var folder in slides.Values)
                assets.DeleteSlides(folder);
            throw;
        }
    }));

    // --- Zapis ---

    private static LayoutPackage CreatePackage(LayoutProfile profile, MonitorLayout monitors, bool includesNotes)
    {
        var layout = new LayoutProfile { Name = profile.Name, IsGridEnabled = profile.IsGridEnabled, GridSizeDip = profile.GridSizeDip };
        layout.CopyWidgetsFrom(profile.Widgets, profile.Placements);
        foreach (var widget in layout.Widgets)
        {
            if (!includesNotes)
                widget.Notes = [];
            if (widget.Action is { Kind: ClickActionKind.OpenFile or ClickActionKind.OpenFolder, Target: { } target })
                widget.Action.Target = PortablePath.Pack(target);
        }

        // Tylko użyte ekrany: layout z samego drugiego ekranu ma trafić u odbiorcy na główny.
        var screens = layout.Placements
            .Select(placement => FindScreen(placement, profile, monitors))
            .DistinctBy(screen => screen.Key).OrderBy(screen => screen.Order).ToList();
        foreach (var placement in layout.Placements)
        {
            var key = FindScreen(placement, profile, monitors).Key;
            placement.MonitorId = null;
            placement.FallbackMonitorIndex = screens.FindIndex(screen => screen.Key == key);
        }

        return new LayoutPackage { Layout = layout, Screens = [.. screens.Select(screen => GetSize(screen.Monitor))] };
    }

    private static (string Key, int Order, MonitorSnapshot? Monitor) FindScreen(
        WidgetPlacement placement, LayoutProfile profile, MonitorLayout monitors)
    {
        var monitor = placement.MonitorId is { Length: > 0 } id
            ? monitors.FindById(id) ?? profile.KnownMonitors.Find(known => known.MonitorId == id)
            : monitors.Monitors.ElementAtOrDefault(placement.FallbackMonitorIndex);
        var index = monitor is null ? -1 : monitors.Monitors.ToList().FindIndex(connected => connected.MonitorId == monitor.MonitorId);
        // Odłączone ekrany po podłączonych.
        return (monitor?.MonitorId ?? placement.MonitorId ?? $"#{placement.FallbackMonitorIndex}",
            index >= 0 ? index : monitors.Monitors.Count + placement.FallbackMonitorIndex, monitor);
    }

    private static LayoutScreen GetSize(MonitorSnapshot? monitor) => monitor is null ? new LayoutScreen(0, 0)
        : new LayoutScreen(monitor.WorkingAreaPx.Width / monitor.DpiScale, monitor.WorkingAreaPx.Height / monitor.DpiScale);

    private void Write(ZipArchive archive, LayoutPackage package, bool includesSlides)
    {
        var widgets = package.Layout.Widgets;
        foreach (var name in widgets.SelectMany(widget => widget.ImageFileNames).Distinct())
        {
            if (assets.FindImage(name) is { } path)
                AddFile(archive, path, ImagesFolder + name, CompressionLevel.NoCompression);
        }

        foreach (var name in widgets.Select(widget => widget.Shape.SvgFileName).OfType<string>().Distinct())
        {
            if (assets.FindShape(name) is { } path)
                AddFile(archive, path, ShapesFolder + name, CompressionLevel.Optimal);
        }

        var slideFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in widgets.SelectMany(widget => widget.Elements).Where(element => !string.IsNullOrWhiteSpace(element.Folder)))
        {
            var folder = element.Folder!;
            if (!includesSlides || element.Kind != ElementKind.Slideshow)
            {
                // Zdjęcia odbiorcy z takiego samego folderu, np. Obrazy; inna ścieżka nic by u niego nie znaczyła.
                element.Folder = PortablePath.Pack(folder) is var packed && PortablePath.IsPacked(packed) && !assets.IsSlidesDirectory(folder) ? packed : null;
                continue;
            }

            if (!slideFolders.TryGetValue(folder, out var target))
            {
                slideFolders.Add(folder, target = $"{SlidesFolder}{slideFolders.Count}");
                var number = 0;
                foreach (var file in ReadSlides(folder))
                    AddFile(archive, file.FullName, $"{target}/{number++:D5}{file.Extension.ToLowerInvariant()}", CompressionLevel.NoCompression);
            }

            element.Folder = target;
        }

        using var stream = archive.CreateEntry(ManifestName, CompressionLevel.Optimal).Open();
        JsonSerializer.Serialize(stream, package, ConfigStore.JsonOptions);
    }

    private static void AddFile(ZipArchive archive, string path, string name, CompressionLevel compression) =>
        archive.CreateEntryFromFile(path, name, compression);

    private static List<FileInfo> ReadSlides(string folder)
    {
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateFiles().Where(file => IsImage(file.Name))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Odłączony dysk: pokaz będzie u odbiorcy pusty, tak jak teraz tutaj.
            return [];
        }
    }

    // --- Odczyt ---

    private void Extract(ZipArchive archive, Dictionary<string, string> images, Dictionary<string, string> shapes, Dictionary<string, string> slides)
    {
        foreach (var entry in archive.Entries)
        {
            // Nazw z pliku używamy tylko do dopasowania; na dysk trafiają nasze, więc nie wyjdą poza magazyn.
            var name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith(ImagesFolder, StringComparison.OrdinalIgnoreCase) && IsImage(name))
            {
                using var stream = entry.Open();
                images[name[ImagesFolder.Length..]] = assets.SaveImage(stream, GetExtension(name));
            }
            else if (name.StartsWith(ShapesFolder, StringComparison.OrdinalIgnoreCase) && GetExtension(name) == ".svg")
            {
                using var reader = new StreamReader(entry.Open());
                shapes[name[ShapesFolder.Length..]] = assets.SaveShape(reader.ReadToEnd());
            }
            else if (name.StartsWith(SlidesFolder, StringComparison.OrdinalIgnoreCase) && IsImage(name))
            {
                var source = name[..name.LastIndexOf('/')];
                if (!slides.TryGetValue(source, out var folder))
                    slides.Add(source, folder = assets.CreateSlidesDirectory());
                using var stream = entry.Open();
                // Data ustala kolejność pokazu.
                assets.SaveSlide(folder, stream, GetExtension(name), entry.LastWriteTime.UtcDateTime);
            }
        }
    }

    private static string? Rename(Dictionary<string, string> names, string? name) => name is null ? null : names.GetValueOrDefault(name);

    private static string? UnpackSlideFolder(string? folder, Dictionary<string, string> slides) => folder is null ? null
        : slides.TryGetValue(folder, out var imported) ? imported
        : PortablePath.IsPacked(folder) ? PortablePath.Unpack(folder) : null;

    private static void UnpackAction(ActionConfig action)
    {
        if (action.Target is not { } target)
            return;
        if (action.Kind is ClickActionKind.OpenFile or ClickActionKind.OpenFolder)
            action.Target = PortablePath.Unpack(target);
        // Samo sprawdzenie, czy istnieje plik na obcym serwerze, wysłałoby mu dane logowania Windows.
        if (Environment.ExpandEnvironmentVariables(action.Target).Trim().Trim('"').Replace('/', '\\').StartsWith(@"\\", StringComparison.Ordinal))
            (action.Kind, action.Target) = (ClickActionKind.None, null);
    }

    /// <summary>
    /// Położenie jest ułamkiem ekranu, a rozmiar nie, dlatego na innym ekranie skalujemy sam rozmiar.
    /// Bierzemy ciaśniejszy z wymiarów, więc widgety, które na siebie nie zachodziły, nadal nie zachodzą.
    /// </summary>
    private static void FitToScreen(WidgetPlacement placement, List<LayoutScreen> screens, MonitorLayout monitors)
    {
        var monitor = monitors.Monitors.ElementAtOrDefault(placement.FallbackMonitorIndex);
        placement.MonitorId = monitor?.MonitorId;
        if (monitor is null || screens.ElementAtOrDefault(placement.FallbackMonitorIndex) is not { WidthDip: > 0, HeightDip: > 0 } source)
            return;

        var target = GetSize(monitor);
        var ownScale = placement is { ScaleWithMonitorHeight: true, ReferenceWorkingAreaHeightDip: > 0 }
            ? source.HeightDip / placement.ReferenceWorkingAreaHeightDip.Value : 1;
        var fit = Math.Min(target.WidthDip / source.WidthDip, target.HeightDip / source.HeightDip);
        var scale = ownScale * fit;
        if (!double.IsFinite(scale) || scale <= 0)
            return;
        // Przez skalowanie z ekranem, a nie przez zmianę rozmiaru: inaczej pierwsza edycja przywróciłaby dawny rozmiar.
        placement.ScaleWithMonitorHeight |= Math.Abs(fit - 1) > SameSizeTolerance;
        placement.ReferenceWorkingAreaHeightDip = target.HeightDip / (placement.ScaleWithMonitorHeight ? scale : 1);
    }

    private static string GetExtension(string name) => Path.GetExtension(name).ToLowerInvariant();

    private static bool IsImage(string name) => AssetStorageService.SupportedImageExtensions.Contains(GetExtension(name));

    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or InvalidOperationException or FormatException or ArgumentException or NotSupportedException)
        {
            throw new LayoutPackageException("Plik z layoutem jest uszkodzony.", ex);
        }
    }
}
