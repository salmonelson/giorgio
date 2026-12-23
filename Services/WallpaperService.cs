using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Giorgio.Interop;
using Giorgio.Models;

namespace Giorgio.Services;

/// <param name="Image">Tapeta tak, jak widać ją na ekranie, piksel w piksel.</param>
public sealed record MonitorWallpaper(string MonitorId, PixelRect BoundsPx, BitmapSource Image);

/// <summary>
/// Odczytuje tapety ekranów. Obrazy są w pamięci tylko wtedy, gdy ktoś ich używa (<see cref="Watch"/>).
/// Używać z wątku UI.
/// </summary>
public sealed class WallpaperService : IDisposable
{
    private const int MaxImagePixels = 2560;

    /// <summary>Przy tapecie wyśrodkowanej i sąsiadującej liczy się oryginalny rozmiar obrazu.</summary>
    private const int MaxUnscaledImagePixels = 7680;

    /// <summary>Pokaz slajdów zmienia tapetę bez pewnego powiadomienia.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    private readonly MonitorService _monitorService;
    private readonly ImageLoaderService _imageLoader;
    private readonly RenderWorker _renderWorker;
    private readonly Logger _logger;
    private readonly DispatcherTimer _pollTimer = new() { Interval = PollInterval };
    private WallpaperState? _state;
    private int _watcherCount;
    private Task? _refresh;
    private bool _refreshAgain;
    private bool _hasFailed;
    private bool _isDisposed;

    public WallpaperService(
        MonitorService monitorService, ImageLoaderService imageLoader, RenderWorker renderWorker, Logger logger)
    {
        _monitorService = monitorService;
        _imageLoader = imageLoader;
        _renderWorker = renderWorker;
        _logger = logger;
        _pollTimer.Tick += OnRefreshNeeded;
        _monitorService.WallpaperChanged += OnRefreshNeeded;
        _monitorService.LayoutRefreshed += OnRefreshNeeded;
    }

    /// <summary>Tapety są gotowe albo się zmieniły.</summary>
    public event EventHandler? Changed;

    /// <summary>Puste, dopóki nikt nie obserwuje tapet albo trwa pierwsze wczytywanie.</summary>
    public IReadOnlyList<MonitorWallpaper> Current { get; private set; } = [];

    public MonitorWallpaper? Find(string monitorId) => Current.FirstOrDefault(wallpaper => wallpaper.MonitorId == monitorId);

    /// <summary>Utrzymuje aktualne tapety w pamięci do czasu zwolnienia zwróconego obiektu.</summary>
    public IDisposable Watch()
    {
        if (_watcherCount++ == 0)
        {
            _pollTimer.Start();
            _ = RefreshAsync();
        }

        return new Watcher(this);
    }

    /// <summary>Sprawdza, czy tapety się zmieniły. Nie rzuca wyjątków.</summary>
    public Task RefreshAsync()
    {
        if (_refresh is { IsCompleted: false })
        {
            _refreshAgain = true;
            return _refresh;
        }

        return _refresh = RefreshLoopAsync();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _pollTimer.Stop();
        _monitorService.WallpaperChanged -= OnRefreshNeeded;
        _monitorService.LayoutRefreshed -= OnRefreshNeeded;
    }

    private void OnRefreshNeeded(object? sender, EventArgs e)
    {
        if (_watcherCount > 0)
            _ = RefreshAsync();
    }

    private async Task RefreshLoopAsync()
    {
        do
        {
            _refreshAgain = false;
            var monitors = _monitorService.Current.Monitors;
            try
            {
                var previous = _state;
                var state = await Task.Run(() => ReadState(monitors));
                _hasFailed = false;
                if (state == previous)
                    continue;

                var wallpapers = await _renderWorker.RunAsync(() => RenderWallpapers(state, monitors));
                if (_isDisposed || _watcherCount == 0)
                    return;
                _state = state;
                Current = wallpapers;
                Changed?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                // Sprawdzamy co pół minuty, więc trwały kłopot zapisujemy w logu tylko raz.
                if (!_hasFailed)
                    _logger.Warning("Nie udało się odczytać tapety pulpitu.", ex);
                _hasFailed = true;
            }
        }
        while (_refreshAgain && !_isDisposed);
    }

    private static WallpaperState ReadState(IReadOnlyList<MonitorSnapshot> monitors)
    {
        var desktop = DesktopWallpaper.Create();
        try
        {
            desktop.GetPosition(out var position);
            desktop.GetBackgroundColor(out var color);
            desktop.GetMonitorDevicePathCount(out var count);

            var paths = new List<(string Id, PixelRect? Bounds)>();
            for (uint i = 0; i < count; i++)
            {
                desktop.GetMonitorDevicePathAt(i, out var id);
                // Dla monitorów niedawno odłączonych system zwraca tu błąd.
                paths.Add((id, desktop.GetMonitorRect(id, out var rect) == 0
                    ? new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)
                    : null));
            }

            var files = monitors.Select(monitor =>
            {
                var match = paths.Find(path => string.Equals(path.Id, monitor.MonitorId, StringComparison.OrdinalIgnoreCase)).Id
                    ?? paths.Find(path => path.Bounds == monitor.BoundsPx).Id;
                return new WallpaperFile(monitor.MonitorId, monitor.BoundsPx, FindFile(desktop, match));
            });
            return new WallpaperState(
                position, Color.FromRgb((byte)color, (byte)(color >> 8), (byte)(color >> 16)), new EquatableList<WallpaperFile>(files));
        }
        finally
        {
            Marshal.FinalReleaseComObject(desktop);
        }
    }

    private static ImageFile? FindFile(IDesktopWallpaper desktop, string? monitorPath)
    {
        // Pusta ścieżka to jednolity kolor zamiast tapety.
        if (desktop.GetWallpaper(monitorPath, out var path) != 0 || string.IsNullOrEmpty(path))
            return null;

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            // Oryginał mógł zostać usunięty; system wyświetla własną kopię.
            file = new FileInfo(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Themes\TranscodedWallpaper"));
        }

        return file.Exists ? new ImageFile(file.FullName, file.LastWriteTimeUtc) : null;
    }

    private IReadOnlyList<MonitorWallpaper> RenderWallpapers(WallpaperState state, IReadOnlyList<MonitorSnapshot> monitors)
    {
        var limit = state.Position is DesktopWallpaperPosition.Center or DesktopWallpaperPosition.Tile
            ? MaxUnscaledImagePixels : MaxImagePixels;
        var images = state.Files.Select(file => file.Image).OfType<ImageFile>().Distinct()
            .ToDictionary(file => file, file => TryLoad(file.Path, limit));

        var desktopLeft = monitors.Count == 0 ? 0 : monitors.Min(monitor => monitor.BoundsPx.Left);
        var desktopTop = monitors.Count == 0 ? 0 : monitors.Min(monitor => monitor.BoundsPx.Top);
        var desktop = monitors.Count == 0 ? Rect.Empty : new Rect(
            desktopLeft, desktopTop,
            monitors.Max(monitor => monitor.BoundsPx.Right) - desktopLeft,
            monitors.Max(monitor => monitor.BoundsPx.Bottom) - desktopTop);

        // Gotowy obraz w rozmiarze ekranu: przesuwany widget nie musi za każdym razem skalować całej tapety.
        return [.. state.Files.Select(file =>
        {
            var drawing = CreateDrawing(
                file.Image is { } image ? images[image] : null, state.Position, state.Color, file.BoundsPx, desktop);
            return new MonitorWallpaper(file.MonitorId, file.BoundsPx, RenderWorker.Render(
                Math.Max(1, file.BoundsPx.Width), Math.Max(1, file.BoundsPx.Height), context => context.DrawDrawing(drawing)));
        })];
    }

    private BitmapSource? TryLoad(string path, int maxPixelSize)
    {
        try
        {
            return _imageLoader.Load(path, maxPixelSize);
        }
        catch (ImageLoadException ex)
        {
            _logger.Warning($"Nie udało się wczytać tapety {path}.", ex);
            return null;
        }
    }

    /// <summary>Odtwarza sposób dopasowania tapety wybrany w ustawieniach Windows.</summary>
    internal static Drawing CreateDrawing(
        BitmapSource? image, DesktopWallpaperPosition position, Color color, PixelRect bounds, Rect desktop)
    {
        var area = new Rect(0, 0, bounds.Width, bounds.Height);
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(area) };
        using (var context = drawing.Open())
        {
            context.DrawRectangle(new SolidColorBrush(color), null, area);
            if (image is not null)
            {
                if (position == DesktopWallpaperPosition.Tile)
                {
                    context.DrawRectangle(new ImageBrush(image)
                    {
                        TileMode = TileMode.Tile,
                        Viewport = new Rect(0, 0, image.PixelWidth, image.PixelHeight),
                        ViewportUnits = BrushMappingMode.Absolute
                    }, null, area);
                }
                else
                {
                    var target = position == DesktopWallpaperPosition.Span
                        ? Rect.Offset(desktop, -bounds.Left, -bounds.Top) : area;
                    context.DrawImage(image, Fit(new Size(image.PixelWidth, image.PixelHeight), target, position));
                }
            }
        }

        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        drawing.Freeze();
        return drawing;
    }

    private static Rect Fit(Size image, Rect target, DesktopWallpaperPosition position)
    {
        var scaleX = target.Width / image.Width;
        var scaleY = target.Height / image.Height;
        (scaleX, scaleY) = position switch
        {
            DesktopWallpaperPosition.Center => (1, 1),
            DesktopWallpaperPosition.Stretch => (scaleX, scaleY),
            DesktopWallpaperPosition.Fit => (Math.Min(scaleX, scaleY), Math.Min(scaleX, scaleY)),
            _ => (Math.Max(scaleX, scaleY), Math.Max(scaleX, scaleY))
        };
        var size = new Size(image.Width * scaleX, image.Height * scaleY);
        return new Rect(new Point(
            target.X + (target.Width - size.Width) / 2, target.Y + (target.Height - size.Height) / 2), size);
    }

    private void StopWatching()
    {
        if (--_watcherCount > 0)
            return;
        _pollTimer.Stop();
        _state = null;
        Current = [];
    }

    private sealed class Watcher(WallpaperService service) : IDisposable
    {
        private WallpaperService? _service = service;

        public void Dispose()
        {
            _service?.StopWatching();
            _service = null;
        }
    }

    private sealed record ImageFile(string Path, DateTime LastWriteUtc);

    private sealed record WallpaperFile(string MonitorId, PixelRect BoundsPx, ImageFile? Image);

    private sealed record WallpaperState(
        DesktopWallpaperPosition Position, Color Color, EquatableList<WallpaperFile> Files);

    /// <summary>Lista porównywana po zawartości, żeby rozpoznać brak zmian.</summary>
    private sealed class EquatableList<T>(IEnumerable<T> items) : List<T>(items), IEquatable<EquatableList<T>>
    {
        public bool Equals(EquatableList<T>? other) => other is not null && this.SequenceEqual(other);
        public override bool Equals(object? obj) => Equals(obj as EquatableList<T>);
        public override int GetHashCode() => Count;
    }
}
