using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Giorgio.Models;

namespace Giorgio.Services;

/// <param name="BrokenFile">Dokąd przeniesiono nieczytelną konfigurację; null, gdy wczytanie się powiodło.</param>
/// <param name="PreservedBackupFile">Kopia ostatniego config.json.bak, zachowana przy uszkodzeniu konfiguracji.</param>
/// <param name="IsDemo">Uruchomiono layout pokazowy: przy pierwszym starcie albo zamiast layoutów ze starszej wersji.</param>
public sealed record ConfigLoadResult(string? BrokenFile = null, string? PreservedBackupFile = null, bool IsDemo = false)
{
    public bool WasReset => BrokenFile is not null;
}

/// <summary>Przechowuje bieżącą konfigurację i zapisuje ją atomowo. Używać z wątku UI.</summary>
public sealed class ConfigStore(AppPaths paths, Logger logger)
{
    private const double MinSizeDip = 16;
    private const double MaxSizeDip = 8192;

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // null w polu, które go nie dopuszcza, ma być błędem odczytu, a nie późniejszym NullReferenceException.
        RespectNullableAnnotations = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AssetStorageService _assets = new(paths, logger);

    private string BackupFile => AtomicFile.GetBackupPath(paths.ConfigFile);

    public AppConfig Current { get; private set; } = AppConfig.CreateDefault();

    /// <summary>Zgłaszane po każdym udanym zapisie.</summary>
    public event EventHandler? Saved;

    public event EventHandler<Exception>? SaveFailed;

    /// <summary>
    /// Wczytuje konfigurację. Brak pliku i plik ze starszej wersji oznaczają layout pokazowy. Uszkodzony plik odkłada na bok i zaczyna od pustej konfiguracji.
    /// Błędy dostępu do pliku (np. blokada) przepuszcza: plik może być poprawny,
    /// więc zastąpienie go pustą konfiguracją skasowałoby dane użytkownika.
    /// </summary>
    public ConfigLoadResult Load()
    {
        if (!File.Exists(paths.ConfigFile))
        {
            Current = DemoLayout.Create(_assets, logger);
            Save();
            return new ConfigLoadResult(IsDemo: true);
        }

        var json = File.ReadAllText(paths.ConfigFile);
        try
        {
            if (Parse(json) is { } config)
            {
                Current = config;
                return new ConfigLoadResult();
            }

            Current = DemoLayout.Create(_assets, logger);
            if (Save())
                DeleteOldLayouts();
            return new ConfigLoadResult(IsDemo: true);
        }
        catch (JsonException ex)
        {
            var result = SetAsideBrokenFiles();
            logger.Error($"Konfiguracja jest nieczytelna. Przeniesiono ją do {result.BrokenFile}.", ex);
            Current = AppConfig.CreateDefault();
            return result;
        }
    }

    /// <summary>Zapisuje <see cref="Current"/>. Przy błędzie poprzedni plik pozostaje nienaruszony.</summary>
    public bool Save()
    {
        try
        {
            Normalize(Current);
            AtomicFile.Write(paths.ConfigFile, JsonSerializer.SerializeToUtf8Bytes(Current, JsonOptions));
        }
        catch (Exception ex)
        {
            logger.Error("Nie udało się zapisać konfiguracji.", ex);
            SaveFailed?.Invoke(this, ex);
            return false;
        }

        Saved?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <returns>Null, gdy konfiguracja pochodzi ze starszej wersji aplikacji.</returns>
    private static AppConfig? Parse(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject
            ?? throw new JsonException("Plik konfiguracji jest pusty.");
        try
        {
            var version = node["SchemaVersion"]?.GetValue<int>() ?? AppConfig.CurrentSchemaVersion;
            // Nowszy schemat też odkładamy na bok: zapis starszą wersją usunąłby nieznane jej dane.
            if (version > AppConfig.CurrentSchemaVersion)
                throw new JsonException($"Nieobsługiwana wersja schematu: {version}.");
            if (version < AppConfig.CurrentSchemaVersion)
                return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
        {
            // Tak JsonNode zgłasza wartość innego typu niż oczekiwany i powtórzone pola.
            throw new JsonException("Plik konfiguracji ma niepoprawną budowę.", ex);
        }

        var config = node.Deserialize<AppConfig>(JsonOptions)!;
        Normalize(config);
        return config;
    }

    /// <summary>Usuwa kopie dawnych konfiguracji oraz obrazki i kształty, których nie używa już żaden layout.</summary>
    private void DeleteOldLayouts()
    {
        var usedImages = Current.AllWidgets.SelectMany(widget => widget.ImageFileNames).ToHashSet();
        var files = Directory.EnumerateFiles(paths.Root, "config.v*.json").Append(BackupFile).ToList();
        if (Directory.Exists(paths.ShapesDirectory))
            files.AddRange(Directory.EnumerateFiles(paths.ShapesDirectory));
        if (Directory.Exists(paths.SlidesDirectory))
            files.AddRange(Directory.EnumerateFiles(paths.SlidesDirectory, "*", SearchOption.AllDirectories));
        if (Directory.Exists(paths.ImagesDirectory))
            files.AddRange(Directory.EnumerateFiles(paths.ImagesDirectory).Where(file => !usedImages.Contains(Path.GetFileName(file))));

        foreach (var file in files)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.Warning($"Nie udało się usunąć pliku {file}.", ex);
            }
        }

        logger.Info("Layouty ze starszej wersji zastąpiono pokazowym.");
    }

    private ConfigLoadResult SetAsideBrokenFiles()
    {
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);

        // Kolejne zapisy nadpisałyby .bak pustą konfiguracją, dlatego odkładamy też ostatnią dobrą kopię.
        string? preservedBackup = null;
        if (File.Exists(BackupFile))
        {
            preservedBackup = Path.Combine(paths.Root, $"config.backup.{timestamp}.json");
            File.Copy(BackupFile, preservedBackup);
        }

        var brokenFile = Path.Combine(paths.Root, $"config.broken.{timestamp}.json");
        File.Move(paths.ConfigFile, brokenFile);
        return new ConfigLoadResult(brokenFile, preservedBackup);
    }

    /// <summary>Naprawia wartości poprawne składniowo, ale nieużywalne (np. po ręcznej edycji pliku).</summary>
    internal static void Normalize(AppConfig config)
    {
        config.Profiles.RemoveAll(profile => profile is null);

        if (config.Profiles.Count == 0)
            config.Profiles.Add(new LayoutProfile());
        if (config.Profiles.All(profile => profile.Id != config.ActiveProfileId))
            config.ActiveProfileId = config.Profiles[0].Id;

        // Okna i położenia są przypisane do identyfikatorów, więc powtórzony (np. po ręcznej edycji) trzeba wymienić.
        var usedIds = new HashSet<Guid>();
        foreach (var profile in config.Profiles)
        {
            profile.Widgets.RemoveAll(widget => widget is null);
            foreach (var widget in profile.Widgets.Where(widget => !usedIds.Add(widget.Id)))
                usedIds.Add(widget.Id = Guid.NewGuid());
        }

        foreach (var widget in config.AllWidgets)
        {
            widget.Notes.RemoveAll(note => string.IsNullOrWhiteSpace(note?.Text));
            foreach (var part in widget.Colors.Where(color => color.Value is null).Select(color => color.Key).ToList())
                widget.Colors.Remove(part);
            NormalizeElements(widget);
            widget.EffectStrength = ClampFinite(widget.EffectStrength, 0, 1, 0.4);
            widget.Clock.FontWeight = Math.Clamp(widget.Clock.FontWeight, 1, 999);
            widget.WidthDip = ClampFinite(widget.WidthDip, MinSizeDip, MaxSizeDip, 200);
            widget.HeightDip = ClampFinite(widget.HeightDip, MinSizeDip, MaxSizeDip, 200);
            widget.Opacity = ClampFinite(widget.Opacity, 0.05, 1, 1);
        }

        foreach (var profile in config.Profiles)
        {
            profile.GridSizeDip = ClampFinite(profile.GridSizeDip,
                LayoutProfile.MinGridSizeDip, LayoutProfile.MaxGridSizeDip, LayoutProfile.DefaultGridSizeDip);
            profile.KnownMonitors.RemoveAll(monitor => monitor is null);
            profile.Placements.RemoveAll(placement => placement is null);

            foreach (var placement in profile.Placements)
            {
                placement.AnchorLeft = ClampFinite(placement.AnchorLeft, 0, 1, 0.4);
                placement.AnchorTop = ClampFinite(placement.AnchorTop, 0, 1, 0.3);
                placement.WidthDip = ClampFinite(placement.WidthDip, MinSizeDip, MaxSizeDip, 200);
                placement.HeightDip = ClampFinite(placement.HeightDip, MinSizeDip, MaxSizeDip, 200);
                placement.FallbackMonitorIndex = Math.Max(0, placement.FallbackMonitorIndex);
                if (placement.ReferenceWorkingAreaHeightDip is { } height && !(double.IsFinite(height) && height > 0))
                    placement.ReferenceWorkingAreaHeightDip = null;
            }
        }
    }

    private static void NormalizeElements(WidgetDefinition widget)
    {
        widget.Elements.RemoveAll(element => element is null);
        widget.EnsureContentElement();
        var usedIds = new HashSet<Guid>();
        foreach (var element in widget.Elements)
        {
            if (!usedIds.Add(element.Id))
                usedIds.Add(element.Id = Guid.NewGuid());
            element.Frame = element.Frame?.Normalize();
            element.Opacity = ClampFinite(element.Opacity, 0, 1, 1);
            if (element.Kind == ElementKind.Text)
                (element.Text ??= new TextConfig()).FontWeight = Math.Clamp(element.Text.FontWeight, 1, 999);
            element.SlideSeconds = ClampFinite(
                element.SlideSeconds, WidgetElement.MinSlideSeconds, WidgetElement.MaxSlideSeconds, 10);
            element.TransitionSeconds = ClampFinite(
                element.TransitionSeconds, WidgetElement.MinTransitionSeconds, WidgetElement.MaxTransitionSeconds, 1);
        }

        NormalizeAnimations(widget.Animations);

        var parts = widget.Media.Parts;
        parts.RemoveAll(part => part is null);
        foreach (var part in parts)
        {
            part.Frame = part.Frame.Normalize();
            part.Rounding = ClampFinite(part.Rounding, 0, 1, 0);
        }

        if (parts.Count > 0)
            MediaLayout.AddMissing(parts, new System.Windows.Size(widget.WidthDip, widget.HeightDip));

        if (widget.Shape is { PathWidth: not > 0 } or { PathHeight: not > 0 })
            widget.Shape.PathWidth = widget.Shape.PathHeight = null;
    }

    private static void NormalizeAnimations(List<AnimationConfig> animations)
    {
        animations.RemoveAll(animation => animation is null);
        var usedIds = new HashSet<Guid>();
        foreach (var animation in animations)
        {
            if (!usedIds.Add(animation.Id))
                usedIds.Add(animation.Id = Guid.NewGuid());
            animation.DurationSeconds = ClampFinite(
                animation.DurationSeconds, AnimationConfig.MinDurationSeconds, AnimationConfig.MaxDurationSeconds, 0.5);
            animation.HoldSeconds = ClampFinite(
                animation.HoldSeconds, AnimationConfig.MinHoldSeconds, AnimationConfig.MaxHoldSeconds, 3);
            animation.Curve = animation.Curve.IsValid ? animation.Curve.Limit() : EasingCurve.Smooth;
            animation.ReturnCurve = animation.ReturnCurve.IsValid ? animation.ReturnCurve.Limit() : EasingCurve.Smooth;
            animation.EffectStrength = ClampFinite(animation.EffectStrength, 0, 1, 0.4);
            animation.TargetOpacity = ClampFinite(animation.TargetOpacity, 0, 1, 0.2);
            animation.BlurStrength = ClampFinite(animation.BlurStrength, 0, 1, 0.3);
            animation.TargetScale = ClampFinite(animation.TargetScale, 0, AnimationConfig.MaxScale, 1.2);
            animation.RotationDegrees = ClampFinite(
                animation.RotationDegrees, -AnimationConfig.MaxRotation, AnimationConfig.MaxRotation, 90);
        }
    }

    private static double ClampFinite(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
