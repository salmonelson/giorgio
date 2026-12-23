using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>
/// Edytuje kopię roboczą widgeta. Podgląd na pulpicie jej nie zapisuje,
/// więc zamknięcie edytora zawsze przywraca ostatnio zapisany stan.
/// </summary>
public sealed partial class WidgetEditorViewModel : ObservableObject, IDisposable
{
    public const double MinSizeDip = 32;
    public const double MaxSizeDip = 2000;

    private const string SamplePath =
        "M50 88 C20 65 5 48 5 30 A22 22 0 0 1 50 22 A22 22 0 0 1 95 30 C95 48 80 65 50 88 Z";

    private readonly WidgetManagerService _widgetManager;
    private readonly AssetStorageService _assets;
    private readonly SvgShapeService _shapeService;
    private readonly ImageLoaderService _imageLoader;
    private readonly WidgetDefinition _draft;

    /// <summary>Cel wpisany dla każdego rodzaju akcji, żeby zmiana rodzaju nie mieszała ścieżek z linkami.</summary>
    private readonly Dictionary<ClickActionKind, string> _actionTargets = [];

    private readonly DispatcherTimer _desktopPreviewTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };

    /// <summary>Pliki użyte w tej sesji; przy zamknięciu usuwamy te, do których nie odwołuje się żaden zapisany widget.</summary>
    private readonly HashSet<string> _touchedShapes = [];
    private readonly HashSet<string> _touchedImages = [];

    private string? _uploadedSvgFileName;
    private bool _isDisposed;

    public WidgetEditorViewModel(
        WidgetDefinition source,
        bool isNew,
        WidgetManagerService widgetManager,
        WidgetServices services,
        ColorPaletteViewModel palette,
        GoogleCalendarViewModel googleCalendar)
    {
        _widgetManager = widgetManager;
        _assets = services.Assets;
        _shapeService = services.Shapes;
        _imageLoader = services.Images;
        Palette = palette;
        GoogleCalendar = googleCalendar;
        _draft = source.Clone();
        WindowTitle = isNew ? "Nowy widget" : $"Edycja: {source.Name}";

        Touch(_touchedShapes, _draft.Shape.SvgFileName);
        _draft.EnsureContentElement();
        foreach (var fileName in _draft.ImageFileNames)
            Touch(_touchedImages, fileName);
        if (_draft.Shape.Kind == ShapeKind.UploadedSvg)
            _uploadedSvgFileName = _draft.Shape.SvgFileName;
        else
            _draft.Shape.SvgFileName = null; // Podgląd figur z kreatora powstaje z parametrów, nie z zapisanego pliku.

        UpdateContentColors();
        Preview = new WidgetViewModel(_draft, services, isEditorPreview: true) { Location = widgetManager.GetDesktopLocation(source) };
        Elements = new ElementsEditorViewModel(_draft, Preview, OnElementsChanged);
        Path = new PathEditorViewModel(_draft, Preview, services.Shapes, OnPathChanged, ExpandCanvas);
        Animations = new AnimationsEditorViewModel(_draft, Preview, Elements, OnAnimationsChanged);
        Animations.Motion.Redrawn += (_, _) => OnPropertyChanged(nameof(IsMotionEditing));
        Preview.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(ShapeError));
            Path.Sync();
            Animations.Motion.Sync();
        };
        _desktopPreviewTimer.Tick += (_, _) => UpdateDesktopPreview();
        Refresh();
        _ = palette.RefreshAsync();
    }

    /// <summary>Prośba o zamknięcie okna po udanym zapisie.</summary>
    public event EventHandler? CloseRequested;

    public WidgetViewModel Preview { get; }

    /// <summary>Podpowiadane kolory, wspólne dla wszystkich edytorów.</summary>
    public ColorPaletteViewModel Palette { get; }

    public GoogleCalendarViewModel GoogleCalendar { get; }

    [ObservableProperty]
    public partial string WindowTitle { get; private set; }

    /// <summary>Co uniemożliwiło zapis; ustawiane tylko przy próbie zapisu i kasowane przy następnej zmianie.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorText { get; private set; }

    public bool HasError => ErrorText is not null;

    /// <summary>Krótkie potwierdzenie zapisu bez zamykania edytora.</summary>
    [ObservableProperty]
    public partial bool IsSavedMessageVisible { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPathEditing))]
    [NotifyPropertyChangedFor(nameof(IsMotionEditing))]
    public partial int SelectedTabIndex { get; set; }

    /// <summary>Elementy widgeta i ich układ.</summary>
    public ElementsEditorViewModel Elements { get; }

    /// <summary>Punkty własnego kształtu.</summary>
    public PathEditorViewModel Path { get; }

    public AnimationsEditorViewModel Animations { get; }

    /// <summary>Podgląd pokazuje punkty kształtu zamiast ramek elementów.</summary>
    public bool IsPathEditing => IsCustomPath && !IsCutout && SelectedTabIndex == (int)EditorTab.Shape;

    /// <summary>Podgląd pokazuje ścieżkę ruchu zamiast ramek elementów.</summary>
    public bool IsMotionEditing =>
        !IsCutout && SelectedTabIndex == (int)EditorTab.Animations && Animations.Motion.Path is not null;

    public bool CanArrangeElements => !IsCutout && !IsPathEditing && !IsMotionEditing;

    /// <summary>Pokazuje na pulpicie niezapisane zmiany i odświeża je na bieżąco.</summary>
    [ObservableProperty]
    public partial bool IsDesktopPreviewEnabled { get; set; }

    // --- Ogólne ---

    public IReadOnlyList<Option<WidgetType>> TypeOptions { get; } =
    [
        new(WidgetType.ImageShortcut, "Obrazki i pokazy slajdów"),
        new(WidgetType.Cutout, "Wycięty obrazek"),
        new(WidgetType.ClockImage, "Zegar"),
        new(WidgetType.MediaPlayer, "Odtwarzacz muzyki"),
        new(WidgetType.NoteList, "Lista"),
        new(WidgetType.Calendar, "Kalendarz")
    ];

    public string Name
    {
        get => _draft.Name;
        set => Edit(Name, value, v => _draft.Name = v, Change.None);
    }

    public WidgetType Type
    {
        get => _draft.Type;
        set
        {
            if (value == Type)
                return;
            // Listę nazywa się na widgecie, więc w edytorze pole nazwy znika i nie może zostać puste.
            if (value == WidgetType.NoteList && (string.IsNullOrWhiteSpace(Name) || Name == new WidgetDefinition().Name))
                Name = "Lista";
            Edit(Type, value, v => _draft.Type = v, Change.Reload);
            Elements.OnTypeChanged();
            OnPropertyChanged(nameof(IsClock));
            OnPropertyChanged(nameof(IsCutout));
            OnPropertyChanged(nameof(IsComposed));
            OnPropertyChanged(nameof(HasContentTab));
            OnPropertyChanged(nameof(IsPathEditing));
            OnPropertyChanged(nameof(IsMedia));
            OnPropertyChanged(nameof(CanMatchCover));
            OnPropertyChanged(nameof(HasNameField));
            OnPropertyChanged(nameof(IsCalendar));
            OnPropertyChanged(nameof(HasContentColors));
            OnPropertyChanged(nameof(HasTextFont));
            OnPropertyChanged(nameof(ContentFont));
            UpdateContentColors();
        }
    }

    public bool IsClock => Type == WidgetType.ClockImage;
    public bool IsCutout => Type == WidgetType.Cutout;

    /// <summary>Widget złożony z kształtu, tła i elementów.</summary>
    public bool IsComposed => !IsCutout;
    public bool HasContentTab => Type != WidgetType.ImageShortcut;
    public bool IsMedia => Type == WidgetType.MediaPlayer;
    public bool IsNotes => Type == WidgetType.NoteList;
    public bool HasNameField => !IsNotes;
    public bool IsCalendar => Type == WidgetType.Calendar;

    /// <summary>Typy ze wspólnymi ustawieniami koloru tekstu i wyróżnień.</summary>
    public bool HasContentColors => IsMedia || IsNotes || IsCalendar;

    /// <summary>Typy, których cała treść jest napisana jedną czcionką.</summary>
    public bool HasTextFont => HasContentColors;

    public double WidthDip
    {
        get => _draft.WidthDip;
        set => Resize(value, value / _draft.WidthDip * _draft.HeightDip, isWidthLeading: true);
    }

    public double HeightDip
    {
        get => _draft.HeightDip;
        set => Resize(value / _draft.HeightDip * _draft.WidthDip, value, isWidthLeading: false);
    }

    public bool LockAspectRatio
    {
        get => _draft.LockAspectRatio;
        set => Edit(LockAspectRatio, value, v => _draft.LockAspectRatio = v, Change.None);
    }

    public double OpacityPercent
    {
        get => _draft.Opacity * 100;
        set => Edit(OpacityPercent, value, v => _draft.Opacity = Math.Clamp(v / 100, 0.05, 1), Change.Visual);
    }

    // --- Kształt ---

    public IReadOnlyList<Option<ShapeKind>> ShapeOptions { get; } =
    [
        new(ShapeKind.Rectangle, "Prostokąt"),
        new(ShapeKind.Ellipse, "Koło / elipsa"),
        new(ShapeKind.Polygon, "Wielokąt foremny"),
        new(ShapeKind.Star, "Gwiazda"),
        new(ShapeKind.CustomPath, "Własny kształt (punkty)"),
        new(ShapeKind.UploadedSvg, "Plik SVG")
    ];

    public ShapeKind ShapeKind
    {
        get => _draft.Shape.Kind;
        set
        {
            // Punkt wyjścia to obecny kształt; przykład zastępuje go tylko wtedy, gdy nie da się go rozłożyć.
            if (value == ShapeKind.CustomPath && string.IsNullOrWhiteSpace(_draft.Shape.PathData))
            {
                if (!Path.TryConvertCurrentShape())
                    SetTypedPath(SamplePath);
                OnPropertyChanged(nameof(PathData));
            }

            _draft.Shape.SvgFileName = value == ShapeKind.UploadedSvg ? _uploadedSvgFileName : null;
            Edit(ShapeKind, value, v => _draft.Shape.Kind = v, Change.Reload);
            OnPropertyChanged(nameof(IsRectangle));
            OnPropertyChanged(nameof(IsPolygon));
            OnPropertyChanged(nameof(IsStar));
            OnPropertyChanged(nameof(HasShapeRotation));
            OnPropertyChanged(nameof(IsCustomPath));
            OnPropertyChanged(nameof(IsUploadedSvg));
            OnPropertyChanged(nameof(IsPathEditing));
        }
    }

    public bool IsRectangle => ShapeKind == ShapeKind.Rectangle;
    public bool IsPolygon => ShapeKind == ShapeKind.Polygon;
    public bool IsStar => ShapeKind == ShapeKind.Star;
    public bool HasShapeRotation => IsPolygon || IsStar;
    public bool IsCustomPath => ShapeKind == ShapeKind.CustomPath;
    public bool IsUploadedSvg => ShapeKind == ShapeKind.UploadedSvg;

    public double CornerRadius
    {
        get => _draft.Shape.CornerRadius;
        set => Edit(CornerRadius, value, v => _draft.Shape.CornerRadius = v, Change.Reload);
    }

    public double PolygonSides
    {
        get => _draft.Shape.PolygonSides;
        set => Edit(PolygonSides, value, v => _draft.Shape.PolygonSides = (int)Math.Round(v), Change.Reload);
    }

    public double StarPoints
    {
        get => _draft.Shape.StarPoints;
        set => Edit(StarPoints, value, v => _draft.Shape.StarPoints = (int)Math.Round(v), Change.Reload);
    }

    public double StarInnerRadiusPercent
    {
        get => _draft.Shape.StarInnerRadiusRatio * 100;
        set => Edit(StarInnerRadiusPercent, value, v => _draft.Shape.StarInnerRadiusRatio = v / 100, Change.Reload);
    }

    public double ShapeRotation
    {
        get => _draft.Shape.RotationDegrees;
        set => Edit(ShapeRotation, value, v => _draft.Shape.RotationDegrees = v, Change.Reload);
    }

    public string PathData
    {
        get => _draft.Shape.PathData ?? "";
        set => Edit(PathData, value, SetTypedPath, Change.Reload);
    }

    /// <summary>Błąd wpisywanej ścieżki. Brak wybranego pliku SVG to jeszcze nie błąd.</summary>
    public string? ShapeError => Preview.Shape is null && IsCustomPath ? Preview.ErrorMessage : null;

    public string BorderColor
    {
        get => _draft.Shape.BorderColor;
        set => Edit(BorderColor, value, v => _draft.Shape.BorderColor = v, Change.Visual);
    }

    public bool AutoBorderColor
    {
        get => _draft.Shape.AutoBorderColor;
        set
        {
            Edit(AutoBorderColor, value, v => _draft.Shape.AutoBorderColor = v, Change.Visual);
            OnPropertyChanged(nameof(IsBorderColorManual));
        }
    }

    public bool IsBorderColorManual => !AutoBorderColor;

    public double BorderThickness
    {
        get => _draft.Shape.BorderThickness;
        set => Edit(BorderThickness, value, v => _draft.Shape.BorderThickness = v, Change.Visual);
    }

    public IReadOnlyList<Option<HoverEffect>> HoverOptions { get; } =
    [
        new(HoverEffect.None, "Brak"),
        new(HoverEffect.Shadow, "Cień")
    ];

    public HoverEffect HoverEffect
    {
        get => _draft.HoverEffect;
        set => Edit(HoverEffect, value, v => _draft.HoverEffect = v, Change.Visual);
    }

    public bool HasShadow
    {
        get => _draft.Shape.HasShadow;
        set => Edit(HasShadow, value, v => _draft.Shape.HasShadow = v, Change.Visual);
    }

    public bool UseOpacityMask
    {
        get => _draft.Shape.UseOpacityMask;
        set => Edit(UseOpacityMask, value, v => _draft.Shape.UseOpacityMask = v, Change.Visual);
    }

    // --- Tło i efekt ---

    public bool IsBackgroundTransparent
    {
        get => !_draft.HasBackgroundColor;
        set
        {
            Edit(IsBackgroundTransparent, value, v => _draft.HasBackgroundColor = !v, BackgroundChange);
            OnPropertyChanged(nameof(HasBackgroundColor));
            OnPropertyChanged(nameof(CanMatchCover));
        }
    }

    public bool HasBackgroundColor => _draft.HasBackgroundColor;
    public bool CanMatchCover => IsMedia && HasBackgroundColor;

    /// <summary>Kolor tła odtwarzacza wynika z okładki.</summary>
    public bool MatchesBackgroundToCover
    {
        get => _draft.Media.MatchesBackgroundToCover;
        set => Edit(MatchesBackgroundToCover, value, v => _draft.Media.MatchesBackgroundToCover = v, Change.Visual);
    }

    /// <summary>Od tła zależy też kolor panelu dnia, który powstaje razem z treścią kalendarza.</summary>
    private Change BackgroundChange => IsCalendar ? Change.Reload : Change.Visual;

    public string BackgroundColor
    {
        get => _draft.BackgroundColor;
        set => Edit(BackgroundColor, value, v => _draft.BackgroundColor = v, BackgroundChange);
    }

    public IReadOnlyList<Option<ImageEffect>> EffectOptions { get; } =
    [
        new(ImageEffect.None, "Brak"),
        new(ImageEffect.Blur, "Rozmycie"),
        new(ImageEffect.Pixelate, "Pikselizacja"),
        new(ImageEffect.FrostedGlass, "Zamglone szkło"),
        new(ImageEffect.LiquidGlass, "Płynne szkło")
    ];

    public ImageEffect Effect
    {
        get => _draft.Effect;
        set
        {
            Edit(Effect, value, v => _draft.Effect = v, Change.Visual);
            OnPropertyChanged(nameof(HasEffect));
            Elements.NotifyEffect();
        }
    }

    public bool HasEffect => Effect != ImageEffect.None;

    public IReadOnlyList<Option<EffectScope>> EffectScopeOptions { get; } =
    [
        new(EffectScope.Widget, "Cały widget"),
        new(EffectScope.Background, "Tylko tło")
    ];

    public EffectScope EffectScope
    {
        get => _draft.EffectScope;
        set
        {
            Edit(EffectScope, value, v => _draft.EffectScope = v, Change.Visual);
            Elements.NotifyEffect();
        }
    }

    public double EffectStrengthPercent
    {
        get => _draft.EffectStrength * 100;
        set => Edit(EffectStrengthPercent, value, v => _draft.EffectStrength = Math.Clamp(v / 100, 0, 1), Change.Visual);
    }

    // --- Wycięty obrazek ---

    public bool HasCutoutImage => _draft.Cutout.ImageFileName is not null;

    /// <summary>Ostrzeżenie, gdy wybrany obrazek nie ma przezroczystego tła.</summary>
    [ObservableProperty]
    public partial string? CutoutWarning { get; private set; }

    public bool IsCutoutFlipped
    {
        get => _draft.Cutout.FlipHorizontal;
        set => Edit(IsCutoutFlipped, value, v => _draft.Cutout.FlipHorizontal = v, Change.Reload);
    }

    // --- Treść ---

    public string TextColor
    {
        get => _draft.TextColor;
        set
        {
            Edit(TextColor, value, v => _draft.TextColor = v, Change.Reload);
            RefreshContentColors();
        }
    }

    public string AccentColor
    {
        get => _draft.AccentColor;
        set
        {
            Edit(AccentColor, value, v => _draft.AccentColor = v, Change.Reload);
            RefreshContentColors();
        }
    }

    /// <summary>Kolory pozostałych części treści.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ContentColorViewModel> PartColors { get; private set; } = [];

    private void UpdateContentColors() => PartColors =
        [.. ContentColors.GetRoles(_draft).Select(role => new ContentColorViewModel(role, _draft, EditPartColor))];

    private void RefreshContentColors()
    {
        foreach (var color in PartColors)
            color.Refresh();
    }

    private void EditPartColor(ContentColorRole role, string? value) =>
        Edit(role.Get(_draft), value, v => role.Set(_draft, v), Change.Reload, propertyName: nameof(PartColors));

    // --- Podkład pod sterowaniem odtwarzacza ---

    /// <summary>Półprzezroczysta czerń odcina jasne przyciski od każdej okładki.</summary>
    private const string DefaultBackColor = "#99000000";

    public bool HasButtonsBack
    {
        get => _draft.Media.ButtonsBackColor is not null;
        set
        {
            Edit(HasButtonsBack, value, v => _draft.Media.ButtonsBackColor = v ? DefaultBackColor : null, Change.Visual);
            OnPropertyChanged(nameof(ButtonsBackColor));
        }
    }

    public string ButtonsBackColor
    {
        get => _draft.Media.ButtonsBackColor ?? DefaultBackColor;
        set
        {
            if (HasButtonsBack)
                Edit(ButtonsBackColor, value, v => _draft.Media.ButtonsBackColor = v, Change.Visual);
        }
    }

    public bool HasProgressBack
    {
        get => _draft.Media.ProgressBackColor is not null;
        set
        {
            Edit(HasProgressBack, value, v => _draft.Media.ProgressBackColor = v ? DefaultBackColor : null, Change.Visual);
            OnPropertyChanged(nameof(ProgressBackColor));
        }
    }

    public string ProgressBackColor
    {
        get => _draft.Media.ProgressBackColor ?? DefaultBackColor;
        set
        {
            if (HasProgressBack)
                Edit(ProgressBackColor, value, v => _draft.Media.ProgressBackColor = v, Change.Visual);
        }
    }

    public string ContentFont
    {
        get => IsMedia ? _draft.Media.FontFamily : _draft.FontFamily;
        set
        {
            // Lista odsyła null, gdy zapisanej czcionki nie ma na tym komputerze.
            if (string.IsNullOrEmpty(value))
                return;
            if (IsMedia)
                Edit(ContentFont, value, v => _draft.Media.FontFamily = v, Change.Visual);
            else
                Edit(ContentFont, value, v => _draft.FontFamily = v, Change.Reload);
        }
    }

    public IReadOnlyList<string> ClockFormats { get; } =
        ["HH:mm", "HH:mm:ss", "h:mm tt", "ddd HH:mm", "d MMMM", "dd.MM.yyyy"];

    public IReadOnlyList<FontOption> FontOptions => FontCatalog.Options;

    public IReadOnlyList<Option<ClockStyle>> ClockStyleOptions { get; } =
    [
        new(ClockStyle.Digital, "Cyfrowy"),
        new(ClockStyle.Analog, "Ze wskazówkami")
    ];

    public ClockStyle ClockStyle
    {
        get => _draft.Clock.Style;
        set
        {
            if (value == ClockStyle)
                return;
            Elements.ResetContentFrame();
            Edit(ClockStyle, value, v => _draft.Clock.Style = v, Change.Reload);
            OnPropertyChanged(nameof(IsAnalogClock));
            OnPropertyChanged(nameof(IsDigitalClock));
            OnPropertyChanged(nameof(HasClockFont));
            UpdateContentColors();
        }
    }

    public bool IsAnalogClock => ClockStyle == ClockStyle.Analog;
    public bool IsDigitalClock => !IsAnalogClock;

    /// <summary>Na zegarze widać cyfry, więc czcionka ma znaczenie.</summary>
    public bool HasClockFont => IsDigitalClock || DialMarks is DialMarks.Numbers or DialMarks.RomanNumbers;

    public string ClockFormat
    {
        get => _draft.Clock.Format;
        set
        {
            EditClock(ClockFormat, value ?? "", (clock, v) => clock.Format = v);
            OnPropertyChanged(nameof(IsClockFormatInvalid));
        }
    }

    public bool IsClockFormatInvalid => !ClockFace.IsValidFormat(ClockFormat);

    public string ClockColor
    {
        get => _draft.Clock.Color;
        set
        {
            Edit(ClockColor, value, v => _draft.Clock.Color = v, Change.Reload);
            RefreshContentColors();
        }
    }

    public string ClockFont
    {
        get => _draft.Clock.FontFamily;
        set
        {
            // Lista odsyła null, gdy zapisanej czcionki nie ma na tym komputerze.
            if (string.IsNullOrEmpty(value))
                return;
            EditClock(ClockFont, value, (clock, v) => clock.FontFamily = v);
            OnPropertyChanged(nameof(ClockWeightOptions));
            OnPropertyChanged(nameof(HasClockWeights));
            OnPropertyChanged(nameof(ClockWeight));
        }
    }

    /// <summary>Grubości, które wybrana czcionka naprawdę ma.</summary>
    public IReadOnlyList<Option<int>> ClockWeightOptions => GetWeightOptions(ClockFont);

    public bool HasClockWeights => ClockWeightOptions.Count > 1;

    /// <summary>Używana grubość; zapisana może być inna, jeśli czcionka jej nie ma.</summary>
    public int? ClockWeight
    {
        get => FontCatalog.FindTypeface(ClockFont, _draft.Clock.FontWeight).Weight.ToOpenTypeWeight();
        set
        {
            // Lista odsyła null, gdy po zmianie czcionki wymienia swoje pozycje.
            if (value is { } weight)
                EditClock(ClockWeight, weight, (clock, _) => clock.FontWeight = weight);
        }
    }

    public IReadOnlyList<Option<DialMarks>> DialMarkOptions { get; } =
    [
        new(DialMarks.Ticks, "Kreski"),
        new(DialMarks.Numbers, "Cyfry"),
        new(DialMarks.RomanNumbers, "Cyfry rzymskie"),
        new(DialMarks.None, "Bez oznaczeń")
    ];

    public DialMarks DialMarks
    {
        get => _draft.Clock.DialMarks;
        set
        {
            Edit(DialMarks, value, v => _draft.Clock.DialMarks = v, Change.Reload);
            UpdateContentColors();
            OnPropertyChanged(nameof(HasClockFont));
        }
    }

    public bool HasSecondHand
    {
        get => _draft.Clock.HasSecondHand;
        set => Edit(HasSecondHand, value, v => _draft.Clock.HasSecondHand = v, Change.Reload);
    }

    public string SecondHandColor
    {
        get => _draft.Clock.SecondHandColor;
        set => Edit(SecondHandColor, value, v => _draft.Clock.SecondHandColor = v, Change.Reload);
    }

    /// <summary>Zmiana, po której napis zegara ma inne proporcje.</summary>
    private void EditClock<T>(T current, T value, Action<ClockConfig, T> assign, [CallerMemberName] string? propertyName = null)
    {
        var previousAspectRatio = ClockFace.Create(_draft.Clock).AspectRatio;
        Edit(current, value, v =>
        {
            assign(_draft.Clock, v);
            Elements.AdaptClock(previousAspectRatio, ClockFace.Create(_draft.Clock).AspectRatio);
        }, Change.Reload, propertyName);
    }

    internal static IReadOnlyList<Option<int>> GetWeightOptions(string font) =>
        [.. FontCatalog.GetWeights(font).Select(weight => new Option<int>(weight, $"{GetWeightName(weight)} ({weight})"))];

    private static string GetWeightName(int weight) => weight switch
    {
        < 250 => "Bardzo cienka",
        < 350 => "Cienka",
        < 450 => "Zwykła",
        < 550 => "Średnia",
        < 650 => "Półgruba",
        < 750 => "Gruba",
        _ => "Bardzo gruba"
    };

    // --- Akcja ---

    public IReadOnlyList<Option<ClickActionKind>> ActionOptions { get; } =
    [
        new(ClickActionKind.None, "Brak"),
        new(ClickActionKind.OpenFolder, "Otwórz folder"),
        new(ClickActionKind.OpenFile, "Otwórz plik lub program"),
        new(ClickActionKind.OpenUri, "Otwórz stronę internetową"),
        new(ClickActionKind.OpenSpotify, "Otwórz w Spotify")
    ];

    public IReadOnlyList<Option<ClickTrigger>> TriggerOptions { get; } =
    [
        new(ClickTrigger.SingleClick, "Pojedyncze kliknięcie"),
        new(ClickTrigger.DoubleClick, "Podwójne kliknięcie")
    ];

    public ClickActionKind ActionKind
    {
        get => _draft.Action.Kind;
        set
        {
            _actionTargets[_draft.Action.Kind] = ActionTarget;
            _draft.Action.Target = _actionTargets.GetValueOrDefault(value, "");
            Edit(ActionKind, value, v => _draft.Action.Kind = v, Change.None);
            OnPropertyChanged(nameof(ActionTarget));
            OnPropertyChanged(nameof(SpotifyDescription));
            OnPropertyChanged(nameof(IsSpotifyAction));
            OnPropertyChanged(nameof(HasPlainTarget));
            OnPropertyChanged(nameof(HasAction));
            OnPropertyChanged(nameof(CanBrowseTarget));
            OnPropertyChanged(nameof(IsUriAction));
        }
    }

    public bool HasAction => ActionKind != ClickActionKind.None;
    public bool IsSpotifyAction => ActionKind == ClickActionKind.OpenSpotify;
    public bool HasPlainTarget => HasAction && !IsSpotifyAction;

    /// <summary>Co otworzy się w Spotify dla wpisanego tekstu.</summary>
    public string SpotifyDescription =>
        SpotifyLink.Parse(ActionTarget)?.Description ?? "To nie wygląda na link ze Spotify.";

    public bool IsUriAction => ActionKind == ClickActionKind.OpenUri;
    public bool CanBrowseTarget => ActionKind is ClickActionKind.OpenFile or ClickActionKind.OpenFolder;

    public string ActionTarget
    {
        get => _draft.Action.Target ?? "";
        set
        {
            Edit(ActionTarget, value, v => _draft.Action.Target = v, Change.None);
            OnPropertyChanged(nameof(SpotifyDescription));
        }
    }

    public ClickTrigger ActionTrigger
    {
        get => _draft.Action.Trigger;
        set => Edit(ActionTrigger, value, v => _draft.Action.Trigger = v, Change.None);
    }

    // --- Operacje ---

    /// <summary>Sprawdza plik SVG i kopiuje go do magazynu aplikacji.</summary>
    /// <returns>Komunikat błędu albo null.</returns>
    public async Task<string?> UploadShapeAsync(string path)
    {
        try
        {
            var shape = await Task.Run(() => _shapeService.LoadFile(path));
            if (_isDisposed)
                return null;

            _uploadedSvgFileName = _assets.ImportShape(path);
            Touch(_touchedShapes, _uploadedSvgFileName);

            // Rozmiar dopasowany do kształtu, żeby wokół niego nie zostały puste marginesy.
            // Musi być ustawiony po rodzaju: odświeża podgląd także wtedy, gdy zmienił się tylko plik.
            ShapeKind = ShapeKind.UploadedSvg;
            SetSize(_draft.WidthDip, _draft.WidthDip / shape.AspectRatio);
            return null;
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            return ex.Message;
        }
    }

    /// <summary>Sprawdza obrazek, kopiuje go do magazynu aplikacji i dodaje do widgeta.</summary>
    /// <returns>Komunikat błędu albo null.</returns>
    public Task<string?> AddImageAsync(string path) => ImportImageAsync(path, (fileName, _, size) =>
        Elements.AddImage(fileName, System.IO.Path.GetFileName(path), size));

    /// <summary>Ustawia obrazek będący całym widgetem i dopasowuje do niego rozmiar.</summary>
    /// <returns>Komunikat błędu albo null.</returns>
    public Task<string?> UploadCutoutAsync(string path) => ImportImageAsync(path, (fileName, image, size) =>
    {
        _draft.Cutout.ImageFileName = fileName;
        CutoutWarning = ImageLoaderService.HasTransparency(image) ? null
            : "Ten obrazek nie ma przezroczystego tła, więc będzie widoczny jako prostokąt.";
        OnPropertyChanged(nameof(HasCutoutImage));
        SetSize(_draft.WidthDip, _draft.WidthDip * size.Height / size.Width);
    });

    private async Task<string?> ImportImageAsync(string path, Action<string, BitmapSource, Size> use)
    {
        const int sampleSize = 512;
        try
        {
            var (image, size) = await Task.Run(() =>
            {
                // Proporcje pomniejszonej kopii są zaokrąglone, więc rozmiar czytamy z oryginału.
                using var stream = File.OpenRead(path);
                return (_imageLoader.Load(path, sampleSize), ImageLoaderService.ReadSize(stream));
            });
            if (_isDisposed)
                return null;
            var fileName = _assets.ImportImage(path);
            Touch(_touchedImages, fileName);
            use(fileName, image, size);
            return null;
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            return ex.Message;
        }
    }

    /// <summary>Zamienia wybrany kształt na punkty, które można przesuwać na podglądzie.</summary>
    [RelayCommand]
    private void ConvertToPath()
    {
        if (!Path.TryConvertCurrentShape())
        {
            ErrorText = "Ten kształt jest zbyt złożony, żeby edytować jego punkty.";
            return;
        }

        OnPropertyChanged(nameof(PathData));
        ShapeKind = ShapeKind.CustomPath;
    }

    /// <summary>Zapisuje zmiany i pozostawia edytor otwarty.</summary>
    [RelayCommand]
    private void Apply() => IsSavedMessageVisible = TrySave();

    /// <summary>Zapisuje zmiany i zamyka edytor.</summary>
    [RelayCommand]
    private void Finish()
    {
        if (TrySave())
            CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool TrySave()
    {
        IsSavedMessageVisible = false;
        if (FindProblem() is { } problem)
        {
            ErrorText = problem.Message;
            SelectedTabIndex = (int)problem.Tab;
            return false;
        }

        try
        {
            var result = _draft.Clone();
            result.Name = result.Name.Trim();
            if (result.Shape.Kind != ShapeKind.UploadedSvg)
            {
                result.Shape.SvgFileName = _assets.SaveShape(
                    _shapeService.CreateSvg(result.Shape, new Size(result.WidthDip, result.HeightDip)));
                Touch(_touchedShapes, result.Shape.SvgFileName);
            }

            if (!_widgetManager.Commit(result))
            {
                ErrorText = "Nie udało się zapisać konfiguracji. Szczegóły są w logu.";
                return false;
            }

            ErrorText = null;
            WindowTitle = $"Edycja: {result.Name}";
            return true;
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            ErrorText = ex.Message;
            return false;
        }
    }

    partial void OnIsDesktopPreviewEnabledChanged(bool value)
    {
        if (value)
            _widgetManager.Preview(_draft.Clone());
        else
            _widgetManager.EndPreview(_draft.Id);
    }

    private void UpdateDesktopPreview()
    {
        _desktopPreviewTimer.Stop();
        if (IsDesktopPreviewEnabled && !_isDisposed)
            _widgetManager.Preview(_draft.Clone());
    }

    /// <summary>Wspólna reakcja na każdą zmianę kopii roboczej.</summary>
    private void OnDraftChanged()
    {
        ErrorText = null;
        IsSavedMessageVisible = false;
        if (IsDesktopPreviewEnabled && !_desktopPreviewTimer.IsEnabled)
            _desktopPreviewTimer.Start();
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        Preview.Dispose();
        _desktopPreviewTimer.Stop();
        _widgetManager.EndPreview(_draft.Id);
        _widgetManager.ForgetUnsaved(_draft.Id);
        _widgetManager.DeleteUnusedAssets(_touchedShapes, _touchedImages);
    }

    private Problem? FindProblem()
    {
        if (string.IsNullOrWhiteSpace(Name))
            return new Problem("Podaj nazwę widgeta.", EditorTab.General);
        if (IsComposed && IsUploadedSvg && _uploadedSvgFileName is null)
            return new Problem("Wybierz plik SVG albo inny kształt.", EditorTab.Shape);
        if (IsComposed && IsCustomPath && SvgPathValidator.FindError(PathData.Trim()) is { } pathError)
            return new Problem(pathError, EditorTab.Shape);
        if (IsComposed && IsBorderColorManual && !BrushParser.IsValid(BorderColor))
            return new Problem("Kolor obramowania jest niepoprawny.", EditorTab.Shape);
        if (IsClock && IsDigitalClock && IsClockFormatInvalid)
            return new Problem("Format zegara jest niepoprawny.", EditorTab.Content);
        if (IsClock && !BrushParser.IsValid(ClockColor))
            return new Problem("Kolor zegara jest niepoprawny.", EditorTab.Content);
        if (IsClock && IsAnalogClock && HasSecondHand && !BrushParser.IsValid(SecondHandColor))
            return new Problem("Kolor sekundnika jest niepoprawny.", EditorTab.Content);
        if (HasContentColors && !BrushParser.IsValid(TextColor))
            return new Problem("Kolor tekstu jest niepoprawny.", EditorTab.Content);
        if (HasContentColors && !BrushParser.IsValid(AccentColor))
            return new Problem("Kolor wyróżnień jest niepoprawny.", EditorTab.Content);
        if (PartColors.FirstOrDefault(color => !color.IsValid) is { } invalidColor)
            return new Problem($"Niepoprawny kolor: {invalidColor.Label}.", EditorTab.Content);
        if (IsMedia && !(BrushParser.IsValid(ButtonsBackColor) && BrushParser.IsValid(ProgressBackColor)))
            return new Problem("Kolor podkładu jest niepoprawny.", EditorTab.Content);
        if (IsComposed && HasBackgroundColor && !BrushParser.IsValid(BackgroundColor))
            return new Problem("Kolor tła jest niepoprawny.", EditorTab.General);
        if (IsCutout && !HasCutoutImage)
            return new Problem("Wybierz obrazek.", EditorTab.Content);
        if (IsComposed && _draft.Elements.Exists(element => element is { Kind: ElementKind.Slideshow, Folder: null or "" }))
            return new Problem("Wybierz folder pokazu slajdów.", EditorTab.Elements);
        if (IsComposed && _draft.Elements.Exists(element => element.Text is { } text && !BrushParser.IsValid(text.Color)))
            return new Problem("Kolor tekstu jest niepoprawny.", EditorTab.Elements);
        if (IsMedia && _draft.Media.Parts.Exists(part => part.Color is { } color && !BrushParser.IsValid(color)))
            return new Problem("Kolor części odtwarzacza jest niepoprawny.", EditorTab.Elements);
        if (HasPlainTarget && string.IsNullOrWhiteSpace(ActionTarget))
            return new Problem("Podaj, co ma otworzyć kliknięcie.", EditorTab.Action);
        if (IsUriAction && ClickActionService.NormalizeUri(ActionTarget.Trim()) is null)
            return new Problem("Adres strony jest niepoprawny.", EditorTab.Action);
        if (IsSpotifyAction && SpotifyLink.Parse(ActionTarget) is null)
            return new Problem("To nie jest link ze Spotify. Skopiuj go w Spotify albo wpisz nazwę do wyszukania.", EditorTab.Action);
        if (IsComposed && _draft.Animations.Exists(animation => animation is { Kind: not AnimationKind.WidgetEffect, ElementId: null }))
            return new Problem("Animacja nie ma elementu. Dodaj go w zakładce Elementy albo usuń animację.", EditorTab.Animations);
        return null;
    }

    private void Resize(double width, double height, bool isWidthLeading)
    {
        if (!LockAspectRatio)
        {
            if (isWidthLeading)
                height = _draft.HeightDip;
            else
                width = _draft.WidthDip;
        }

        SetSize(width, height);
    }

    /// <summary>Mieści oba wymiary w limitach; przy blokadzie proporcji skaluje je razem.</summary>
    private void SetSize(double width, double height)
    {
        if (LockAspectRatio)
        {
            var shrink = Math.Min(1, MaxSizeDip / Math.Max(width, height));
            var grow = Math.Max(1, MinSizeDip / Math.Min(width, height));
            (width, height) = (width * shrink * grow, height * shrink * grow);
        }

        var previous = new Size(_draft.WidthDip, _draft.HeightDip);
        _draft.WidthDip = Math.Clamp(width, MinSizeDip, MaxSizeDip);
        _draft.HeightDip = Math.Clamp(height, MinSizeDip, MaxSizeDip);
        OnPropertyChanged(nameof(WidthDip));
        OnPropertyChanged(nameof(HeightDip));
        Path.Resize(previous);
        OnPropertyChanged(nameof(PathData));
        OnDraftChanged();
        Refresh();
    }

    private void OnElementsChanged(bool isReloadNeeded)
    {
        OnDraftChanged();
        if (isReloadNeeded)
            Refresh();
        else
            Preview.NotifyVisualChanged();
    }

    private void OnAnimationsChanged()
    {
        OnDraftChanged();
        Preview.NotifyVisualChanged();
        // Efekt pojawiający się w animacji też ma swój zakres.
        Elements.NotifyEffect();
    }

    private void OnPathChanged()
    {
        OnPropertyChanged(nameof(PathData));
        OnDraftChanged();
        Preview.UpdatePath();
        Elements.NotifyGeometry();
    }

    /// <summary>Powiększa widget, gdy przeciągnięty punkt kształtu wyszedł poza niego.</summary>
    private void ExpandCanvas(Rect area)
    {
        var size = new Size(Math.Min(area.Width, MaxSizeDip), Math.Min(area.Height, MaxSizeDip));
        Elements.ExpandCanvas(area, size);
        Animations.ExpandCanvas(size);
        (_draft.WidthDip, _draft.HeightDip) = (size.Width, size.Height);
        OnPropertyChanged(nameof(WidthDip));
        OnPropertyChanged(nameof(HeightDip));
    }

    private void SetTypedPath(string pathData)
    {
        var shape = _draft.Shape;
        shape.PathData = shape.OriginPathData = pathData;
        shape.PathOrigin = ShapeKind.CustomPath;
        // Wpisana ścieżka ma własną skalę, więc dopasowujemy ją do widgeta według jej krawędzi.
        shape.PathWidth = shape.PathHeight = null;
    }

    /// <summary>
    /// Zapisuje wartość w kopii roboczej. Pola nowo otwartej zakładki odsyłają swoją bieżącą wartość,
    /// a to nie jest zmiana i nie może np. skasować komunikatu o błędzie.
    /// </summary>
    private void Edit<T>(T current, T value, Action<T> assign, Change change, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
            return;

        assign(value);
        OnPropertyChanged(propertyName);
        OnDraftChanged();
        if (change == Change.Visual)
            Preview.NotifyVisualChanged();
        else if (change == Change.Reload)
            Refresh();
    }

    private async void Refresh()
    {
        await Preview.ReloadAsync();
        // Ułożenie automatyczne zależy od wczytanego właśnie kształtu.
        Elements.NotifyGeometry();
    }

    private static void Touch(HashSet<string> files, string? fileName)
    {
        if (fileName is not null)
            files.Add(fileName);
    }

    private static bool IsFileProblem(Exception exception) => exception
        is InvalidShapeException or ImageLoadException or IOException or UnauthorizedAccessException or NotSupportedException;

    private sealed record Problem(string Message, EditorTab Tab);

    /// <summary>Kolejność odpowiada zakładkom w oknie edytora.</summary>
    private enum EditorTab
    {
        General,
        Shape,
        Elements,
        Content,
        Action,
        Animations
    }

    private enum Change
    {
        None,
        Visual,
        Reload
    }
}
