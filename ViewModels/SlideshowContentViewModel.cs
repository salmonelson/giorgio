using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>
/// Pokazuje po kolei obrazki z folderu, od najnowszego, i nadąża za zmianami jego zawartości.
/// W pamięci jest tylko obrazek bieżący, a na czas przejścia także poprzedni.
/// </summary>
public sealed class SlideshowContentViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MissingFolderRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Tyle czekamy z pokazaniem nowego przejścia w edytorze, żeby ruch suwaka nie uruchamiał ich serii.</summary>
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(300);

    private readonly ImageLoaderService _imageLoader;
    private readonly Logger _logger;
    private readonly DispatcherTimer _refreshTimer = new();
    private readonly DispatcherTimer _slideTimer = new();
    private FileSystemWatcher? _watcher;
    private IReadOnlyList<Slide> _slides = [];
    private Slide? _currentSlide;
    private Size _pixelSize = new(1024, 1024);
    private Size _loadedPixelSize;
    private TimeSpan _interval = TimeSpan.FromSeconds(10);
    private int _viewerCount;
    private bool _isLoading;
    private bool _loadAgain;
    private bool _isNextNeeded;
    private bool _isSharperNeeded;
    private bool _isDisposed;
    private BitmapImage? _current;
    private string? _message;

    public SlideshowContentViewModel(string? folder, ImageLoaderService imageLoader, Logger logger)
    {
        Folder = folder;
        _imageLoader = imageLoader;
        _logger = logger;
        _refreshTimer.Tick += (_, _) => Load();
        _slideTimer.Tick += (_, _) =>
        {
            _slideTimer.Stop();
            _isNextNeeded = true;
            Load();
        };
        // Rozmiar, w jakim warto wczytać obrazek, jest znany dopiero po ułożeniu widgeta.
        _refreshTimer.Dispatcher.BeginInvoke(Load);
    }

    public string? Folder { get; }

    /// <summary>Bieżący obrazek; null, gdy nie ma czego pokazać.</summary>
    public BitmapImage? Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    /// <summary>Bieżący obrazek zastąpił inny, a nie ten sam wczytany ponownie, na przykład w lepszej jakości.</summary>
    public bool IsNewSlide { get; private set; }

    /// <summary>Bieżący obrazek ma przezroczyste miejsca.</summary>
    public bool IsTransparent { get; private set; }

    /// <summary>Opis pustego stanu; null, gdy jest obrazek.</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public SlideTransition Transition { get; private set; }

    public TimeSpan TransitionDuration { get; private set; }

    /// <summary>Uwzględnia ustawienia, które nie wymagają ponownego czytania folderu.</summary>
    /// <param name="pixelSize">Rozmiar elementu na ekranie; większych obrazków nie ma po co trzymać w pamięci.</param>
    public void Apply(WidgetElement config, Size pixelSize)
    {
        _pixelSize = pixelSize;
        // Do następnego slajdu może być daleko, więc po powiększeniu widgeta wczytujemy bieżący dokładniej.
        const double noticeable = 1.1;
        if (_currentSlide is not null && !_isSharperNeeded
            && (pixelSize.Width > _loadedPixelSize.Width * noticeable || pixelSize.Height > _loadedPixelSize.Height * noticeable))
        {
            _isSharperNeeded = true;
            ScheduleRefresh(DebounceDelay);
        }

        Transition = config.Transition;
        var interval = TimeSpan.FromSeconds(
            Math.Clamp(config.SlideSeconds, WidgetElement.MinSlideSeconds, WidgetElement.MaxSlideSeconds));
        // Następna zmiana nie może się zacząć przed końcem poprzedniej.
        TransitionDuration = TimeSpan.FromSeconds(Math.Min(
            Math.Clamp(config.TransitionSeconds, WidgetElement.MinTransitionSeconds, WidgetElement.MaxTransitionSeconds),
            interval.TotalSeconds * 0.9));
        if (interval == _interval)
            return;
        _interval = interval;
        if (_slideTimer.IsEnabled)
            ScheduleNextSlide(_interval);
    }

    /// <summary>Wkrótce zmienia obrazek, żeby w edytorze było widać wybrane przejście.</summary>
    public void PreviewTransition()
    {
        if (_slides.Count > 1)
            ScheduleNextSlide(PreviewDelay);
    }

    /// <summary>Ktoś patrzy na pokaz. Bez widzów obrazki się nie zmieniają, żeby ukryty widget niczego nie zużywał.</summary>
    public void AddViewer()
    {
        if (_viewerCount++ == 0)
            ScheduleNextSlide(_interval);
    }

    public void RemoveViewer()
    {
        if (--_viewerCount == 0)
            _slideTimer.Stop();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _refreshTimer.Stop();
        _slideTimer.Stop();
        StopWatching();
    }

    /// <summary>Czyta folder i w razie potrzeby zmienia obrazek. Serię wywołań skleja w jedno kolejne.</summary>
    private async void Load()
    {
        _refreshTimer.Stop();
        if (_isLoading)
        {
            _loadAgain = true;
            return;
        }

        _isLoading = true;
        try
        {
            do
            {
                _loadAgain = false;
                var isNextNeeded = _isNextNeeded;
                _isNextNeeded = false;
                await LoadOnceAsync(isNextNeeded);
            }
            while (_loadAgain && !_isDisposed);
        }
        catch (Exception ex)
        {
            _logger.Error($"Nie udało się odświeżyć pokazu slajdów {Folder}.", ex);
        }
        finally
        {
            _isLoading = false;
            // Trwającego odliczania nie zaczynamy od nowa, bo ciągłe zmiany w folderze zatrzymałyby pokaz.
            if (!_slideTimer.IsEnabled)
                ScheduleNextSlide(_interval);
        }
    }

    private async Task LoadOnceAsync(bool isNextNeeded)
    {
        if (_isDisposed)
            return;
        if (string.IsNullOrWhiteSpace(Folder))
        {
            Message = "Nie wybrano folderu";
            return;
        }

        // Obserwowanie włączamy przed odczytem, żeby nie przegapić pliku dodanego w międzyczasie.
        if (_watcher is null)
        {
            var watcher = await Task.Run(CreateWatcher);
            if (_isDisposed)
            {
                watcher?.Dispose();
                return;
            }

            _watcher = watcher;
        }

        var current = _currentSlide;
        var pixelSize = _pixelSize;
        var isSharperNeeded = _isSharperNeeded;
        _isSharperNeeded = false;
        var (slides, slide, image, isTransparent) =
            await Task.Run(() => FindSlide(current, isNextNeeded, isSharperNeeded, pixelSize));
        if (_isDisposed)
            return;

        _slides = slides ?? [];
        _currentSlide = slide;
        Message = slides is null ? "Folder niedostępny" : slide is null ? "Brak obrazków" : null;
        // Null oznacza, że zostaje dotychczasowy obrazek.
        if (image is not null || slide is null)
        {
            _loadedPixelSize = pixelSize;
            IsNewSlide = slide?.Path != current?.Path;
            IsTransparent = isTransparent;
            Current = image;
        }

        // Dysk wymienny lub sieciowy może wrócić, a bez obserwatora nikt nas o tym nie powiadomi.
        if (slides is null)
            StopWatching();
        if (_watcher is null)
            ScheduleRefresh(MissingFolderRetryDelay);
    }

    /// <returns>
    /// Zawartość folderu (null, gdy nie da się go odczytać), slajd do pokazania i jego obrazek (null, gdy się nie zmienił).
    /// </returns>
    private (IReadOnlyList<Slide>? Slides, Slide? Slide, BitmapImage? Image, bool IsTransparent) FindSlide(
        Slide? current, bool isNextNeeded, bool isSharperNeeded, Size pixelSize)
    {
        if (ReadFolder() is not { } slides)
            return (null, null, null, false);
        if (current is not null && !isNextNeeded && !isSharperNeeded && slides.Contains(current))
            return (slides, current, null, false);

        // Zmieniony plik zostaje na swoim miejscu, a po usuniętym zaczynamy od początku.
        var index = slides.FindIndex(slide => slide.Path == current?.Path);
        var first = isNextNeeded ? index + 1 : Math.Max(0, index);
        for (var i = 0; i < slides.Count; i++)
        {
            var slide = slides[(first + i) % slides.Count];
            // Pozostałe pliki są uszkodzone albo ich nie ma, więc zostajemy przy bieżącym.
            if (slide == current && !isSharperNeeded)
                return (slides, current, null, false);
            try
            {
                var image = _imageLoader.LoadCovering(slide.Path, pixelSize);
                return (slides, slide, image, ImageLoaderService.HasTransparency(image));
            }
            catch (ImageLoadException)
            {
                // Uszkodzony lub właśnie kopiowany plik pomijamy; po zakończeniu kopiowania przyjdzie zdarzenie.
            }
        }

        return (slides, null, null, false);
    }

    private List<Slide>? ReadFolder()
    {
        try
        {
            return [.. new DirectoryInfo(Folder!).EnumerateFiles()
                .Where(file => AssetStorageService.SupportedImageExtensions.Contains(file.Extension.ToLowerInvariant()))
                .Select(file => new Slide(file.FullName, file.LastWriteTimeUtc))
                .OrderByDescending(slide => slide.Changed).ThenBy(slide => slide.Path, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void ScheduleNextSlide(TimeSpan delay)
    {
        _slideTimer.Stop();
        if (_isDisposed || _viewerCount == 0 || _slides.Count < 2)
            return;
        _slideTimer.Interval = delay;
        _slideTimer.Start();
    }

    private FileSystemWatcher? CreateWatcher()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(Folder!)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += OnFolderChanged;
            watcher.Changed += OnFolderChanged;
            watcher.Deleted += OnFolderChanged;
            watcher.Renamed += OnFolderChanged;
            watcher.Error += OnWatcherError;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            watcher?.Dispose();
            return null;
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    // Zdarzenia obserwatora przychodzą z wątku puli, często seriami.
    private void OnFolderChanged(object sender, FileSystemEventArgs e) =>
        _refreshTimer.Dispatcher.BeginInvoke(() => ScheduleRefresh(DebounceDelay));

    private void OnWatcherError(object sender, ErrorEventArgs e) => _refreshTimer.Dispatcher.BeginInvoke(() =>
    {
        // Folder zniknął albo przepełnił się bufor; w obu przypadkach potrzebny jest nowy obserwator.
        if (ReferenceEquals(sender, _watcher))
        {
            StopWatching();
            ScheduleRefresh(DebounceDelay);
        }
    });

    private void ScheduleRefresh(TimeSpan delay)
    {
        if (_isDisposed)
            return;
        _refreshTimer.Stop();
        _refreshTimer.Interval = delay;
        _refreshTimer.Start();
    }

    /// <param name="Changed">Pozwala zauważyć, że plik o tej samej nazwie ma nową zawartość.</param>
    private sealed record Slide(string Path, DateTime Changed);
}
