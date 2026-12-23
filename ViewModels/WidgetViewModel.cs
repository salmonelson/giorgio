using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <param name="Left">Lewa krawędź treści widgeta (bez obramowania) w pikselach fizycznych pulpitu.</param>
/// <param name="Top">Górna krawędź treści widgeta.</param>
/// <param name="PixelsPerDip">Rozmiar na ekranie względem rozmiaru z definicji.</param>
public sealed record DesktopLocation(string MonitorId, double Left, double Top, double PixelsPerDip);

/// <summary>Zasoby i treść jednego widgeta. Wspólne dla okna na pulpicie i podglądu w edytorze.</summary>
public sealed class WidgetViewModel : ObservableObject, IDisposable
{
    private const int MaxImagePixels = 2560;
    private const int CutoutThumbnailPixels = 256;

    /// <summary>Podgląd w edytorze bywa powiększony, więc obrazki pokazu muszą mieć zapas ostrości.</summary>
    private const double PreviewPixelsPerDip = 3;

    private readonly WidgetServices _services;
    private readonly bool _isEditorPreview;
    private readonly WidgetElement _cutoutElement = new() { Frame = new ElementFrame(0, 0, 1, 1) };
    private readonly Dictionary<Guid, ElementFrame> _automaticFrames = [];
    private Task? _reload;
    private bool _reloadAgain;
    private int _shapeVersion;
    private string? _shapeKey;
    private string? _shapeError;
    private string? _imageError;
    private ContentKey? _contentKey;
    private bool _isBeingMoved;
    private DesktopLocation? _location;
    private IDisposable? _wallpaperWatch;
    private IDisposable? _iconsWatch;
    private Task? _update;
    private bool _updateAgain;
    private bool _isDisposed;
    private BitmapSource? _colorSource;
    private Color? _imageColor;
    private Color? _coverColor;
    private BitmapSource? _coverColorSource;

    /// <param name="isEditorPreview">Podgląd w edytorze: pełna rozdzielczość i przykładowy utwór w odtwarzaczu.</param>
    public WidgetViewModel(WidgetDefinition definition, WidgetServices services, bool isEditorPreview = false)
    {
        _services = services;
        _isEditorPreview = isEditorPreview;
        Definition = definition;
        _services.Wallpapers.Changed += OnWallpaperChanged;
        _services.DesktopIcons.Changed += OnIconsChanged;
    }

    /// <summary>Użytkownik zmienił listę na widgecie; definicja ma już nową nazwę i pozycje.</summary>
    public event EventHandler? ListEdited;

    public WidgetDefinition Definition { get; private set; }

    // Definicja nie zgłasza zmian, więc powiązania nie mogą sięgać bezpośrednio do jej właściwości.
    /// <summary>Pełny rozmiar z obramowaniem i cieniem.</summary>
    public double OuterWidthDip => Definition.WidthDip + 2 * FullOutsetDip;
    public double OuterHeightDip => Definition.HeightDip + 2 * FullOutsetDip;

    private double FullOutsetDip => WidgetMetrics.GetOutsetDip(Definition) + OverflowRatio * Definition.WidthDip;

    /// <summary>
    /// W edytorze wystający napis rysuje się na marginesie podglądu. Powiększanie obszaru zmieniałoby skalę
    /// w trakcie przeciągania i napis uciekałby spod kursora.
    /// </summary>
    private double OverflowRatio => _isEditorPreview ? 0 : WidgetMetrics.GetOverflowRatio(Definition);

    /// <summary>Odległość treści od krawędzi widoku, który ma podaną szerokość.</summary>
    public double GetOutset(double viewWidth)
    {
        var decorations = WidgetMetrics.GetOutsetDip(Definition);
        var ratio = OverflowRatio;
        var content = Math.Max(0, viewWidth - 2 * decorations) / (1 + 2 * ratio);
        return decorations + ratio * content;
    }

    public bool IsCutout => Definition.Type == WidgetType.Cutout;

    /// <summary>Null, gdy kształt się jeszcze ładuje albo jest niepoprawny.</summary>
    public SvgShape? Shape { get; private set; }

    /// <summary>Elementy z wczytanymi zasobami, od spodu do wierzchu.</summary>
    public IReadOnlyList<ElementViewModel> Elements { get; private set; } = [];

    public string? ErrorMessage => _shapeError ?? _imageError;

    /// <summary>Treść zależna od typu widgeta; null, gdy widget składa się z samych obrazków.</summary>
    public IDisposable? Content { get; private set; }

    /// <summary>Efekt do narysowania. Rozmycie i szkło o zerowej sile niczego nie zmieniają, więc je pomijamy.</summary>
    public ImageEffect Effect =>
        IsCutout || (Definition is { Effect: ImageEffect.Blur or ImageEffect.LiquidGlass, EffectStrength: <= 0 })
            ? ImageEffect.None : Definition.Effect;

    /// <summary>Widget ma efekt teraz albo będzie go miał w trakcie animacji.</summary>
    public bool CanShowEffect => !IsCutout && Definition.CanShowEffect;

    /// <summary>Null oznacza tło przezroczyste.</summary>
    public Brush? Background => IsCutout || !Definition.HasBackgroundColor ? null
        : MatchesCover && _coverColor is { } color ? CreateCoverBackground(color)
        : BrushParser.Parse(Definition.BackgroundColor, Colors.Black);

    private bool MatchesCover => Definition is { Type: WidgetType.MediaPlayer, HasBackgroundColor: true, Media.MatchesBackgroundToCover: true };

    private SolidColorBrush CreateCoverBackground(Color color)
    {
        color = PaletteExtractor.AdaptToText(color, BrushParser.Parse(Definition.TextColor, Colors.White).Color);
        // Przezroczystość wybrana dla zwykłego koloru obowiązuje także tutaj.
        color.A = BrushParser.Parse(Definition.BackgroundColor, Colors.Black).Color.A;
        return CreateBrush(color);
    }

    /// <summary>Tapeta spod widgeta: efekt na przezroczystym tle obejmuje też to, co przez nie widać.</summary>
    public MonitorWallpaper? Wallpaper =>
        NeedsWallpaper && Location is { } location ? _services.Wallpapers.Find(location.MonitorId) : null;

    /// <summary>Ikony pulpitu, które efekt ma objąć razem z tapetą; null, gdy nie ma ich na tym ekranie.</summary>
    public MonitorIcons? DesktopIcons =>
        NeedsWallpaper && Location is { } location ? _services.DesktopIcons.Find(location.MonitorId) : null;

    public Brush BorderBrush => Definition.Shape.AutoBorderColor && _imageColor is { } color
        ? CreateBrush(color)
        : BrushParser.Parse(Definition.Shape.BorderColor, Colors.White);

    /// <summary>Miejsce na pulpicie, od którego zależy fragment tapety widoczny przez widget.</summary>
    public DesktopLocation? Location
    {
        get => _location;
        set
        {
            var previousScale = _location?.PixelsPerDip;
            if (!SetProperty(ref _location, value))
                return;
            // Na monitorze o większym powiększeniu obrazki pokazu trzeba wczytać dokładniej.
            if (value?.PixelsPerDip != previousScale)
                UpdateSlideshows();
            _ = UpdateDerivedAsync();
        }
    }

    /// <summary>Widget jest właśnie przesuwany, więc prześwituje, żeby było widać, co jest pod nim.</summary>
    public bool IsBeingMoved
    {
        get => _isBeingMoved;
        set => SetProperty(ref _isBeingMoved, value);
    }

    private bool NeedsWallpaper => !IsCutout && CanShowEffect
        && (Background is null or SolidColorBrush { Color.A: < 255 });

    private Size SizeDip => GetSize(Definition);

    /// <summary>Miejsce elementu: wybrane przez użytkownika albo ułożone automatycznie.</summary>
    public ElementFrame GetFrame(WidgetElement element)
    {
        if (element.Frame is { } frame)
            return frame;
        if (Shape is null)
            return new ElementFrame(0, 0, 1, 1);
        if (_automaticFrames.TryGetValue(element.Id, out var cached))
            return cached;

        var shape = Shape.CreateClip(SizeDip);
        var area = element.Kind switch
        {
            ElementKind.Content when Content is ClockContentViewModel clock => clock.Face.Arrange(shape),
            ElementKind.Content => ElementLayout.ArrangeContent(Definition.Type, shape),
            // Ramka obejmuje cały obrazek, więc przesuwając go, można wybrać widoczny fragment.
            ElementKind.Image when GetAspectRatio(element) is { } aspect => ElementLayout.Fit(aspect, shape.Bounds, isCovering: true),
            ElementKind.Text when GetAspectRatio(element) is { } aspect =>
                ElementLayout.Fit(aspect, Rect.Inflate(shape.Bounds, -shape.Bounds.Width * 0.2, -shape.Bounds.Height * 0.2), isCovering: false),
            _ => shape.Bounds
        };
        return _automaticFrames[element.Id] = ElementLayout.ToFrame(area, SizeDip);
    }

    /// <summary>Proporcje, przy których element nie jest zniekształcony ani przycięty; null, gdy pasuje każda ramka.</summary>
    public double? GetAspectRatio(WidgetElement element) => element.Kind switch
    {
        ElementKind.Content => (Content as ClockContentViewModel)?.Face.AspectRatio,
        ElementKind.Slideshow => null,
        ElementKind.Text => element.Text is { } text ? new TextLayout(text).AspectRatio : null,
        _ when Elements.FirstOrDefault(model => model.Config == element) is { } model && GetImage(model) is { } image =>
            (double)image.PixelWidth / image.PixelHeight,
        ElementKind.Cover => 1,
        _ => null
    };

    /// <summary>Części odtwarzacza: ułożone przez użytkownika albo z gotowego układu.</summary>
    public IReadOnlyList<MediaPart> GetMediaParts()
    {
        if (Definition.Media.Parts.Count > 0)
            return Definition.Media.Parts;
        var player = Definition.Elements.Find(element => element.Kind == ElementKind.Content);
        var frame = player is null ? new ElementFrame(0, 0, 1, 1) : GetFrame(player);
        return MediaLayout.Create(MediaLayout.IsWide(
            new Size(frame.Width * Definition.WidthDip, frame.Height * Definition.HeightDip)));
    }

    /// <summary>Obrazek pokazywany przez element; null, gdy go nie ma.</summary>
    public BitmapSource? GetImage(ElementViewModel element) => element.Config.Kind switch
    {
        ElementKind.Cover => (Content as MediaPlayerContentViewModel)?.Cover,
        ElementKind.Slideshow => element.Slideshow?.Current,
        _ => element.Image
    };

    /// <summary>Podmienia definicję i wczytuje to, co się zmieniło.</summary>
    public Task UpdateAsync(WidgetDefinition definition)
    {
        Definition = definition;
        return ReloadAsync();
    }

    /// <summary>
    /// Wczytuje zmieniony kształt, obrazki i treść. Serię wywołań skleja w jedno kolejne, żeby ciągłe zmiany
    /// nie odkładały wyniku w nieskończoność. Nie rzuca wyjątków: błędy trafiają do <see cref="ErrorMessage"/>.
    /// </summary>
    public Task ReloadAsync()
    {
        _reloadAgain = true;
        return _reload is { IsCompleted: false } running ? running : _reload = ReloadLoopAsync();
    }

    private async Task ReloadLoopAsync()
    {
        while (_reloadAgain && !_isDisposed)
        {
            _reloadAgain = false;
            await ReloadOnceAsync();
        }
    }

    private async Task ReloadOnceAsync()
    {
        // Kopia, bo edytor może zmieniać definicję w trakcie wczytywania w tle.
        var snapshot = Definition.Clone();
        var shapeVersion = _shapeVersion;
        var shapeKey = CreateShapeKey(snapshot);
        var reusableShape = shapeKey == _shapeKey ? Shape : null;
        // Pliki w magazynie mają unikalne nazwy i nie zmieniają zawartości, więc ten sam obrazek wystarczy wczytać raz.
        var images = Elements.Where(element => element is { Image: not null, Config.ImageFileName: not null })
            .DistinctBy(element => element.Config.ImageFileName)
            .ToDictionary(element => element.Config.ImageFileName!, element => element.Image!);
        var (shape, shapeError, imageError) = await Task.Run(() => Load(snapshot, reusableShape, images));
        if (_isDisposed)
            return;

        var contentKey = ContentKey.Create(snapshot);
        if (contentKey != _contentKey)
        {
            DisposeContent();
            Content = CreateContent(snapshot);
            if (Content is MediaPlayerContentViewModel player)
                player.PropertyChanged += OnPictureChanged;
            else if (Content is NoteListContentViewModel list)
                list.Edited += OnListEdited;
            _contentKey = contentKey;
        }

        // Przeciągany w tym czasie punkt zmienił już kształt na nowszy.
        if (shapeVersion == _shapeVersion)
            (Shape, _shapeKey, _shapeError) = (shape, shapeKey, shapeError);
        _imageError = imageError;
        UpdateElements(images);
        UpdateLayout();
        // Dopiero z gotowym kolorem, żeby nie mignęło obramowanie w innym.
        await UpdateDerivedAsync();
        if (!_isDisposed)
            OnPropertyChanged(string.Empty);
    }

    /// <summary>
    /// Pokazuje zmienioną ścieżkę natychmiast. Zwykłe wczytywanie działa w tle, więc wypełnienie
    /// zostawałoby za przeciąganym punktem.
    /// </summary>
    public void UpdatePath()
    {
        try
        {
            (Shape, _shapeError) = (_services.Shapes.LoadPath(Definition.Shape), null);
        }
        catch (InvalidShapeException ex)
        {
            (Shape, _shapeError) = (null, ex.Message);
        }

        _shapeKey = CreateShapeKey(Definition);
        _shapeVersion++;
        NotifyVisualChanged();
    }

    /// <summary>Odrysowuje widget po zmianie, która nie wymaga ponownego wczytywania (np. przesunięcia obrazka).</summary>
    public void NotifyVisualChanged()
    {
        UpdateLayout();
        OnPropertyChanged(string.Empty);
        _ = UpdateDerivedAsync();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _services.Wallpapers.Changed -= OnWallpaperChanged;
        _services.DesktopIcons.Changed -= OnIconsChanged;
        _iconsWatch?.Dispose();
        _iconsWatch = null;
        _wallpaperWatch?.Dispose();
        _wallpaperWatch = null;
        DisposeContent();
        foreach (var element in Elements)
            DisposeSlideshow(element.Slideshow);
        Elements = [];
    }

    private void DisposeContent()
    {
        if (Content is MediaPlayerContentViewModel player)
            player.PropertyChanged -= OnPictureChanged;
        else if (Content is NoteListContentViewModel list)
            list.Edited -= OnListEdited;
        Content?.Dispose();
        Content = null;
    }

    private SlideshowContentViewModel CreateSlideshow(string? folder)
    {
        var slideshow = new SlideshowContentViewModel(folder, _services.Images, _services.Logger);
        slideshow.PropertyChanged += OnPictureChanged;
        return slideshow;
    }

    private void DisposeSlideshow(SlideshowContentViewModel? slideshow)
    {
        if (slideshow is null)
            return;
        slideshow.PropertyChanged -= OnPictureChanged;
        slideshow.Dispose();
    }

    private void UpdateElements(Dictionary<string, BitmapImage> images)
    {
        var configs = Definition.Elements;
        if (IsCutout)
        {
            _cutoutElement.ImageFileName = Definition.Cutout.ImageFileName;
            _cutoutElement.FlipHorizontal = Definition.Cutout.FlipHorizontal;
            configs = [_cutoutElement];
        }

        var previous = Elements;
        Elements = [.. configs.Select(config => config.Kind switch
        {
            ElementKind.Image when config.ImageFileName is { } fileName =>
                new ElementViewModel(config, images.GetValueOrDefault(fileName), null),
            // Ten sam folder pokazujemy dalej od bieżącego obrazka, zamiast zaczynać od początku.
            ElementKind.Slideshow => new ElementViewModel(config, null,
                previous.FirstOrDefault(element => element.Config.Id == config.Id && element.Slideshow?.Folder == config.Folder)?.Slideshow
                    ?? CreateSlideshow(config.Folder)),
            _ => new ElementViewModel(config, null, null)
        })];
        foreach (var unused in previous.Select(element => element.Slideshow).Except(Elements.Select(element => element.Slideshow)))
            DisposeSlideshow(unused);
    }

    /// <summary>
    /// Uwzględnia to, co edytor zmienia bez wczytywania: kolejność, ramki i ustawienia elementów oraz wygląd odtwarzacza.
    /// </summary>
    private void UpdateLayout()
    {
        // Ułożenie automatyczne zależy od kształtu, rozmiaru i treści, a policzenie go na nowo jest tanie.
        _automaticFrames.Clear();
        if (!IsCutout)
        {
            // Dodany przed chwilą element pojawi się po wczytaniu.
            Elements = [.. Definition.Elements
                .Select(config => Elements.FirstOrDefault(element => ReferenceEquals(element.Config, config)))
                .OfType<ElementViewModel>()];
        }

        UpdateSlideshows();
        (Content as MediaPlayerContentViewModel)?.ApplyStyle(Definition, GetMediaParts());
    }

    private void UpdateSlideshows()
    {
        var pixelsPerDip = _isEditorPreview ? PreviewPixelsPerDip : Location?.PixelsPerDip ?? 1;
        foreach (var element in Elements)
        {
            if (element.Slideshow is not { } slideshow)
                continue;
            var size = ElementLayout.ToRect(GetFrame(element.Config), SizeDip).Size;
            slideshow.Apply(element.Config, new Size(size.Width * pixelsPerDip, size.Height * pixelsPerDip));
        }
    }

    private void OnPictureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MediaPlayerContentViewModel.Cover) or nameof(SlideshowContentViewModel.Current)))
            return;
        OnPropertyChanged(string.Empty);
        _ = UpdateDerivedAsync();
    }

    private void OnListEdited(object? sender, EventArgs e)
    {
        var list = (NoteListContentViewModel)sender!;
        (Definition.Name, Definition.Notes) = (list.Title, list.CreateNotes());
        ListEdited?.Invoke(this, EventArgs.Empty);
    }

    private void OnWallpaperChanged(object? sender, EventArgs e)
    {
        if (NeedsWallpaper)
            OnPropertyChanged(nameof(Wallpaper));
    }

    private void OnIconsChanged(object? sender, EventArgs e)
    {
        if (NeedsWallpaper)
            OnPropertyChanged(nameof(DesktopIcons));
    }

    /// <summary>
    /// Przelicza to, co wynika z obrazka i położenia: kolor obramowania i potrzebę obserwowania tapety.
    /// Serię zmian skleja w jedno kolejne przeliczenie. Nie rzuca wyjątków.
    /// </summary>
    private Task UpdateDerivedAsync()
    {
        if (_update is { IsCompleted: false })
        {
            _updateAgain = true;
            return _update;
        }

        return _update = UpdateDerivedLoopAsync();
    }

    private async Task UpdateDerivedLoopAsync()
    {
        do
        {
            _updateAgain = false;
            if (_isDisposed)
                return;
            try
            {
                UpdateWallpaperWatch();
                if (await UpdateImageColorAsync())
                    OnPropertyChanged(string.Empty);
            }
            catch (Exception ex)
            {
                _services.Logger.Error($"Widget „{Definition.Name}”: nie udało się dobrać koloru ani tapety.", ex);
            }
        }
        while (_updateAgain);
    }

    private void UpdateWallpaperWatch()
    {
        if (NeedsWallpaper)
        {
            _wallpaperWatch ??= _services.Wallpapers.Watch();
            _iconsWatch ??= _services.DesktopIcons.Watch();
            return;
        }

        _wallpaperWatch?.Dispose();
        _iconsWatch?.Dispose();
        _wallpaperWatch = _iconsWatch = null;
    }

    /// <returns>True, gdy zmienił się któryś z dobieranych kolorów.</returns>
    private async Task<bool> UpdateImageColorAsync()
    {
        if (IsCutout)
            return false;

        var hasChanged = false;
        var cover = (Content as MediaPlayerContentViewModel)?.Cover;
        if (Definition.Shape.AutoBorderColor)
        {
            var source = Elements.Select(GetImage).FirstOrDefault(image => image is not null) ?? cover;
            if (!ReferenceEquals(source, _colorSource))
            {
                _imageColor = await FindColorAsync(source);
                _colorSource = source;
                hasChanged = true;
            }
        }

        if (MatchesCover && !ReferenceEquals(cover, _coverColorSource))
        {
            _coverColor = await FindColorAsync(cover);
            _coverColorSource = cover;
            hasChanged = true;
        }

        return hasChanged;
    }

    private static async Task<Color?> FindColorAsync(BitmapSource? image) =>
        image is null ? null : await Task.Run(() => PaletteExtractor.FindDominant(image));

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private IDisposable? CreateContent(WidgetDefinition snapshot) => snapshot.Type switch
    {
        WidgetType.ClockImage => new ClockContentViewModel(snapshot.Clock),
        WidgetType.MediaPlayer => new MediaPlayerContentViewModel(_services, showSample: _isEditorPreview),
        WidgetType.NoteList => new NoteListContentViewModel(snapshot),
        WidgetType.Calendar => new CalendarContentViewModel(snapshot, _services.Calendar),
        _ => null
    };

    private static string CreateShapeKey(WidgetDefinition widget) => JsonSerializer.Serialize(widget.Type == WidgetType.Cutout
        ? new { Shape = (ShapeConfig?)null, widget.WidthDip, widget.HeightDip }
        : new { Shape = (ShapeConfig?)widget.Shape, widget.WidthDip, widget.HeightDip });

    /// <param name="images">Wczytane już obrazki; metoda dopisuje do nich brakujące.</param>
    private (SvgShape? Shape, string? ShapeError, string? ImageError) Load(
        WidgetDefinition snapshot, SvgShape? reusableShape, Dictionary<string, BitmapImage> images)
    {
        var shape = reusableShape;
        string? shapeError = null;
        try
        {
            shape ??= LoadShape(snapshot);
        }
        catch (Exception ex)
        {
            shapeError = Describe(ex, snapshot, "Nie udało się wczytać kształtu.");
        }

        var isCutout = snapshot.Type == WidgetType.Cutout;
        IEnumerable<string?> files = isCutout ? [snapshot.Cutout.ImageFileName]
            : snapshot.Elements.Where(element => element.Kind == ElementKind.Image).Select(element => element.ImageFileName);
        // Samodzielny obrazek rysuje na pulpicie własne okno; tu wystarczy miniatura na mapę.
        var maxPixels = isCutout && !_isEditorPreview ? CutoutThumbnailPixels : MaxImagePixels;
        string? imageError = null;
        foreach (var fileName in files.OfType<string>().Where(file => !images.ContainsKey(file)))
        {
            try
            {
                images[fileName] = _services.Images.Load(
                    _services.Assets.FindImage(fileName) ?? throw new ImageLoadException("Brak pliku obrazka."), maxPixels);
            }
            catch (Exception ex)
            {
                imageError ??= Describe(ex, snapshot, "Nie udało się wczytać obrazka.");
            }
        }

        return (shape, shapeError, imageError);
    }

    private SvgShape LoadShape(WidgetDefinition snapshot)
    {
        if (snapshot.Type == WidgetType.Cutout)
            return _services.Shapes.LoadText(_services.Shapes.CreateSvg(new ShapeConfig { CornerRadius = 0 }, GetSize(snapshot)));

        var config = snapshot.Shape;
        if (config.Kind == ShapeKind.CustomPath)
            return _services.Shapes.LoadPath(config);
        if (config.SvgFileName is not null || config.Kind == ShapeKind.UploadedSvg)
        {
            return _services.Shapes.LoadFile(_services.Assets.FindShape(config.SvgFileName)
                ?? throw new InvalidShapeException("Brak pliku SVG kształtu."));
        }

        return _services.Shapes.LoadText(_services.Shapes.CreateSvg(config, GetSize(snapshot)));
    }

    private static Size GetSize(WidgetDefinition widget) => new(widget.WidthDip, widget.HeightDip);

    private string Describe(Exception exception, WidgetDefinition snapshot, string fallbackMessage)
    {
        // W edytorze ścieżka jest niepoprawna co kilka wpisanych znaków, a plik SVG nie jest jeszcze wybrany;
        // to nie są zdarzenia do logu.
        var isBeingEdited = exception is InvalidShapeException && snapshot.Shape.SvgFileName is null;
        if (!isBeingEdited)
            _services.Logger.Error($"Widget „{snapshot.Name}” ({snapshot.Id}): błąd zasobów.", exception);
        return exception is InvalidShapeException or ImageLoadException ? exception.Message : fallbackMessage;
    }

    /// <summary>Ustawienia, po których zmianie trzeba utworzyć treść od nowa.</summary>
    private sealed record ContentKey(WidgetType Type, string Settings)
    {
        public static ContentKey Create(WidgetDefinition widget) => new(widget.Type, widget.Type switch
        {
            WidgetType.ClockImage => JsonSerializer.Serialize(widget.Clock),
            // Nazwę i pozycje zmienia sama treść, więc nie są powodem, żeby tworzyć ją od nowa.
            WidgetType.NoteList => JsonSerializer.Serialize(GetStyle(widget), TupleOptions),
            WidgetType.Calendar => JsonSerializer.Serialize((widget.HasBackgroundColor, widget.BackgroundColor, GetStyle(widget)), TupleOptions),
            // Wygląd odtwarzacza zmienia się w miejscu; tworzenie go od nowa gubiłoby na chwilę utwór.
            _ => ""
        });

        private static (string, string, string, Dictionary<ContentColor, string>) GetStyle(WidgetDefinition widget) =>
            (widget.TextColor, widget.AccentColor, widget.FontFamily, widget.Colors);

        private static readonly JsonSerializerOptions TupleOptions = new() { IncludeFields = true };
    }
}
