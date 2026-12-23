using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Kolory podpowiadane przy każdym polu koloru: stałe albo dobrane do tapety lub obrazków w widgetach.</summary>
public sealed partial class ColorPaletteViewModel : ObservableObject
{
    private const int ColorCount = 10;
    private const int WallpaperSampleWidth = 160;

    private static readonly IReadOnlyList<string> StandardColors =
    [
        "#FFFFFFFF", "#FF000000", "#FF6B7280", "#FFEF4444", "#FFF59E0B",
        "#FFFACC15", "#FF22C55E", "#FF06B6D4", "#FF3B82F6", "#FFA855F7"
    ];

    private readonly ConfigStore _configStore;
    private readonly WallpaperService _wallpapers;
    private readonly WidgetManagerService _widgetManager;
    private readonly RenderWorker _renderWorker;
    private readonly Logger _logger;
    private int _version;

    public ColorPaletteViewModel(
        ConfigStore configStore,
        WallpaperService wallpapers,
        WidgetManagerService widgetManager,
        RenderWorker renderWorker,
        Logger logger)
    {
        _configStore = configStore;
        _wallpapers = wallpapers;
        _widgetManager = widgetManager;
        _renderWorker = renderWorker;
        _logger = logger;
    }

    public IReadOnlyList<Option<PaletteKind>> Options { get; } =
    [
        new(PaletteKind.Standard, "Standardowe kolory"),
        new(PaletteKind.Wallpaper, "Kolory tapety"),
        new(PaletteKind.Widgets, "Kolory obrazków w widgetach")
    ];

    public PaletteKind Kind
    {
        get => _configStore.Current.ColorPalette;
        set
        {
            if (value == Kind)
                return;
            _configStore.Current.ColorPalette = value;
            _configStore.Save();
            OnPropertyChanged();
            _ = RefreshAsync();
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<string> Colors { get; private set; } = StandardColors;

    /// <summary>Dlaczego paleta jest pusta; null, gdy są kolory.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Dobiera kolory od nowa. Nie rzuca wyjątków.</summary>
    public async Task RefreshAsync()
    {
        var version = ++_version;
        var kind = Kind;
        IReadOnlyList<string> colors;
        try
        {
            colors = kind switch
            {
                PaletteKind.Wallpaper => await ExtractAsync(await GetWallpaperImagesAsync()),
                PaletteKind.Widgets => await ExtractAsync(_widgetManager.GetImages()),
                _ => StandardColors
            };
        }
        catch (Exception ex)
        {
            _logger.Warning("Nie udało się dobrać palety kolorów.", ex);
            colors = [];
        }

        if (version != _version)
            return;
        Colors = colors;
        Message = colors.Count > 0 ? null
            : kind == PaletteKind.Widgets ? "Żaden widget nie ma jeszcze obrazka." : "Nie udało się odczytać tapety.";
    }

    private static Task<IReadOnlyList<string>> ExtractAsync(IReadOnlyList<BitmapSource> images) => Task.Run(IReadOnlyList<string> () =>
        [.. PaletteExtractor.Extract(images, ColorCount).Select(color => color.ToString())]);

    private async Task<IReadOnlyList<BitmapSource>> GetWallpaperImagesAsync()
    {
        using var watch = _wallpapers.Watch();
        await _wallpapers.RefreshAsync();
        var wallpapers = _wallpapers.Current;
        return await _renderWorker.RunAsync(IReadOnlyList<BitmapSource> () => [.. wallpapers.Select(wallpaper =>
        {
            var scale = WallpaperSampleWidth / (double)wallpaper.BoundsPx.Width;
            return RenderWorker.Render(
                WallpaperSampleWidth, Math.Max(1, (int)(wallpaper.BoundsPx.Height * scale)), context =>
                {
                    context.DrawImage(wallpaper.Image, new Rect(
                        0, 0, WallpaperSampleWidth, wallpaper.BoundsPx.Height * scale));
                });
        })]);
    }
}
