using System.Windows;
using Giorgio.Interop;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>
/// Ozdobny layout w stylu piątej części JoJo. Zaprojektowany dla obszaru roboczego 1920 × 1040
/// i skalowany do głównego ekranu.
/// </summary>
public static class VentoAureoLayout
{
    private const double DesignWidth = 1920;
    private const double DesignHeight = 1040;
    private const double DesignGrid = 20;

    private const string Cream = "#FFF8EDD6";
    private const string Green = "#FF3E6147";
    private const string Pink = "#FFD6287F";
    private const string Gold = "#FFF0B848";
    private const string Brown = "#FF57341F";
    private const string TextFont = "Poppins";
    private const string TitleFont = "Abril Fatface";

    /// <param name="workArea">Obszar roboczy głównego ekranu; w jednostkach niezależnych od DPI.</param>
    /// <exception cref="IOException">Nie udało się zapisać obrazków.</exception>
    public static LayoutProfile Create(AssetStorageService assets, Size workArea)
    {
        // Na węższym ekranie całość jest zmniejszona, żeby kolumny na siebie nie zachodziły.
        var scale = Math.Min(workArea.Width / DesignWidth, workArea.Height / DesignHeight);
        var grid = DesignGrid * scale;
        var profile = new LayoutProfile { Name = "Vento Aureo", LastUsedUtc = DateTime.UtcNow, GridSizeDip = grid };

        // Pozycje są podane w oczkach siatki, więc przesunięty widget da się odstawić dokładnie na miejsce.
        void Place(WidgetDefinition widget, double left, double top)
        {
            profile.Widgets.Add(widget);
            profile.Placements.Add(new WidgetPlacement
            {
                WidgetId = widget.Id, AnchorLeft = left * grid / workArea.Width, AnchorTop = top * grid / workArea.Height,
                WidthDip = widget.WidthDip, HeightDip = widget.HeightDip,
                ScaleWithMonitorHeight = true, ReferenceWorkingAreaHeightDip = workArea.Height / scale
            });
        }

        // Pierwsza kolumna
        Place(CreateScene(assets), 1, 1);
        Place(CreatePicture(assets, "Giorno", "face.jpg", new Size(160, 160)), 1, 11);
        Place(CreateBucciarati(assets), 10, 11);
        Place(CreateCalendar(), 1, 20);
        Place(CreatePlayer(), 1, 36);
        Place(CreatePicture(assets, "Drużyna", "team.jpg", new Size(340, 140)), 1, 44);

        // Druga kolumna
        Place(CreatePicture(assets, "Plakat", "poster.jpg", new Size(340, 520)), 19, 1);
        Place(CreateTeamList(), 19, 28);
        Place(CreateStand(assets), 28, 28);
        Place(CreateAlbum(assets), 19, 44);

        // Medaliony
        Place(CreatePetals(assets), 38, 0);
        Place(CreateMedal(assets, "Dokumenty", "medal-badge.png", Folder(Environment.SpecialFolder.MyDocuments)), 38, 12);
        Place(CreateMedal(assets, "Pobrane", "medal-arrow.png", KnownFolders.GetDownloads()), 45, 12);
        Place(CreateMedal(assets, "Obrazy", "medal-wallet.png", Folder(Environment.SpecialFolder.MyPictures)), 38, 19);
        Place(CreateMedal(assets, "Muzyka", "medal-ladybug.png", Folder(Environment.SpecialFolder.MyMusic)), 45, 19);
        Place(CreateMedal(assets, "Wideo", "medal-revolver.png", Folder(Environment.SpecialFolder.MyVideos)), 38, 26);
        Place(CreateMedal(assets, "Dom", "medal-turtle.png", Folder(Environment.SpecialFolder.UserProfile)), 45, 26);

        // Prawa strona zostaje wolna, bo tam zwykle jest postać z tapety. Liczymy od prawej i dolnej krawędzi.
        var (right, bottom) = (Math.Floor(workArea.Width / grid + 1e-6), Math.Floor(workArea.Height / grid + 1e-6));
        Place(CreateTurtle(assets), right - 46, bottom - 5);
        Place(CreateGlassClock(), right - 13, 1);
        Place(CreateGlassDate(), right - 27, 5);
        return profile;
    }

    /// <summary>Zegar na złotej scenie, która po najechaniu zamienia się w szkło.</summary>
    private static WidgetDefinition CreateScene(AssetStorageService assets)
    {
        var size = new Size(340, 180);
        var clock = new ClockConfig { Format = "HH:mm:ss", FontFamily = TitleFont, FontWeight = 400, Color = Cream };
        var widget = CreateCard("Zegar", size);
        widget.Type = WidgetType.ClockImage;
        widget.Clock = clock;
        widget.EffectScope = EffectScope.Background;
        widget.Elements = [CreateImage(assets, "scene.jpg"), CreateClockElement(clock, new Rect(162, 122, 158, 38), size)];
        widget.Animations = [new AnimationConfig { Effect = ImageEffect.LiquidGlass, EffectStrength = 0.5, DurationSeconds = 0.7 }];
        return widget;
    }

    /// <summary>Obrazek, który po najechaniu powoli się przybliża.</summary>
    private static WidgetDefinition CreatePicture(AssetStorageService assets, string name, string file, Size size)
    {
        var widget = CreateCard(name, size);
        var image = CreateImage(assets, file);
        widget.Elements = [image];
        widget.Animations = [CreateScale(image, 1.1, 1.2, EasingCurve.SlowEnd)];
        return widget;
    }

    /// <summary>Obrazek, który kliknięcie rozbija na piksele.</summary>
    private static WidgetDefinition CreateBucciarati(AssetStorageService assets)
    {
        var widget = CreatePicture(assets, "Bucciarati", "bucciarati.jpg", new Size(160, 160));
        widget.Animations.Add(new AnimationConfig
        {
            Trigger = AnimationTrigger.Click, Effect = ImageEffect.Pixelate, EffectStrength = 0.5, HoldSeconds = 1
        });
        return widget;
    }

    private static WidgetDefinition CreateCalendar()
    {
        var widget = CreateCard("Kalendarz", new Size(340, 300));
        widget.Type = WidgetType.Calendar;
        widget.BackgroundColor = Cream;
        widget.TextColor = Green;
        widget.AccentColor = Pink;
        widget.FontFamily = TextFont;
        widget.Colors = new()
        {
            [ContentColor.Header] = Pink,
            [ContentColor.Weekend] = Pink,
            [ContentColor.TodayMark] = Green,
            [ContentColor.TodayNumber] = Cream
        };
        return widget;
    }

    private static WidgetDefinition CreatePlayer()
    {
        var widget = CreateCard("Odtwarzacz", new Size(340, 140));
        widget.Type = WidgetType.MediaPlayer;
        widget.BackgroundColor = Brown;
        widget.TextColor = Cream;
        widget.AccentColor = Gold;
        widget.Media = new MediaConfig { FontFamily = TextFont, MatchesBackgroundToCover = true };
        widget.Colors = new() { [ContentColor.Title] = Gold, [ContentColor.Buttons] = Gold };
        return widget;
    }

    private static WidgetDefinition CreateTeamList()
    {
        var widget = CreateCard("Drużyna", new Size(160, 300));
        widget.Type = WidgetType.NoteList;
        widget.BackgroundColor = Cream;
        widget.TextColor = Green;
        widget.AccentColor = Pink;
        widget.FontFamily = TextFont;
        widget.Colors = new() { [ContentColor.Header] = Pink, [ContentColor.Bullets] = Pink, [ContentColor.CounterNumber] = Cream };
        widget.Notes =
        [
            .. new[] { "Giorno", "Bucciarati", "Abbacchio", "Mista", "Narancia", "Fugo", "Trish", "Coco Jumbo" }
                .Select(name => new NoteItem { Text = name })
        ];
        return widget;
    }

    /// <summary>Złoty medalion, z którego po najechaniu wyłania się Gold Experience.</summary>
    private static WidgetDefinition CreateStand(AssetStorageService assets)
    {
        var size = new Size(160, 300);
        var emblem = CreateImage(assets, "emblem.png", new Rect(12, 63, 136, 173), size);
        var stand = CreateImage(assets, "stand.png", new Rect(0, 87, 160, 246), size);
        stand.Opacity = 0;
        var widget = CreateCard("Stand", size);
        widget.Elements = [CreateImage(assets, "harlequin.jpg"), emblem, stand];
        widget.Animations =
        [
            CreateScale(emblem, 1.6, 0.5, EasingCurve.Smooth),
            CreateFade(emblem, 0, 0.4),
            CreateFade(stand, 1, 0.4),
            new AnimationConfig
            {
                Kind = AnimationKind.Motion, ElementId = stand.Id, PathData = "M0 0 C0 -4 0 -8 0 -11", DurationSeconds = 0.7,
                Curve = EasingCurve.Overshoot
            }
        ];
        return widget;
    }

    /// <summary>Karta albumu; kliknięcie szuka go w Spotify.</summary>
    private static WidgetDefinition CreateAlbum(AssetStorageService assets)
    {
        var size = new Size(340, 140);
        var cover = CreateImage(assets, "album.jpg", new Rect(16, 16, 112, 108), size);
        var widget = CreateCard("Fighting Gold", size);
        widget.BackgroundColor = Cream;
        widget.Elements = [cover, CreateImage(assets, "logo.png", new Rect(140, 26, 186, 87), size)];
        widget.Action = new ActionConfig { Kind = ClickActionKind.OpenSpotify, Target = "Coda Fighting Gold" };
        widget.Animations =
        [
            new AnimationConfig
            {
                Kind = AnimationKind.ElementChange, Change = ElementChange.Rotation, ElementId = cover.Id, RotationDegrees = -8,
                DurationSeconds = 0.4, Curve = EasingCurve.Overshoot
            }
        ];
        return widget;
    }

    /// <summary>Skrót do folderu z podpisem pod medalionem.</summary>
    private static WidgetDefinition CreateMedal(AssetStorageService assets, string name, string file, string folder)
    {
        var size = new Size(100, 100);
        var medal = CreateImage(assets, file, new Rect(5, 5, 90, 90), size);
        var text = new TextConfig { Value = name, FontFamily = TextFont, Color = Cream, CanOverflow = true };
        // Napis wypełnia wysokość ramki, więc wszystkie podpisy mają pismo tej samej wielkości.
        const double height = 21;
        var width = height * new TextLayout(text).AspectRatio;
        return new WidgetDefinition
        {
            Name = name,
            WidthDip = size.Width,
            HeightDip = size.Height,
            Shape = new ShapeConfig { Kind = ShapeKind.Ellipse },
            HasBackgroundColor = false,
            Elements =
            [
                medal,
                new WidgetElement
                {
                    Kind = ElementKind.Text, Text = text,
                    Frame = ElementLayout.ToFrame(new Rect((size.Width - width) / 2, size.Height + 1, width, height), size)
                }
            ],
            Action = new ActionConfig { Kind = ClickActionKind.OpenFolder, Target = folder },
            Animations = [CreateScale(medal, 1.1, 0.35, EasingCurve.Overshoot)]
        };
    }

    /// <summary>Żółw stojący na dolnej krawędzi ekranu.</summary>
    private static WidgetDefinition CreateTurtle(AssetStorageService assets) => new()
    {
        Name = "Coco Jumbo",
        Type = WidgetType.Cutout,
        WidthDip = 141,
        HeightDip = 100,
        Cutout = new CutoutConfig { ImageFileName = SaveImage(assets, "turtle.png") }
    };

    /// <summary>Płatki, które po najechaniu porywa wiatr.</summary>
    private static WidgetDefinition CreatePetals(AssetStorageService assets)
    {
        var size = new Size(220, 220);
        var file = SaveImage(assets, "petal.png");
        var widget = new WidgetDefinition
        {
            Name = "Płatki",
            WidthDip = size.Width,
            HeightDip = size.Height,
            Shape = new ShapeConfig { CornerRadius = 0 },
            HasBackgroundColor = false
        };
        (double X, double Y, double Size, double Rotation, double Seconds)[] petals =
        [
            (150, 16, 26, 40, 2.4), (60, 34, 18, 120, 3), (186, 84, 22, -30, 2.7),
            (28, 96, 24, 75, 3.4), (104, 118, 30, -65, 2.2), (164, 164, 20, 15, 3.1), (54, 176, 22, 150, 2.6)
        ];
        foreach (var petal in petals)
        {
            var element = new WidgetElement
            {
                ImageFileName = file, SourceName = "petal.png", IsBackground = false,
                Frame = ElementLayout.ToFrame(new Rect(petal.X, petal.Y, petal.Size, petal.Size), size, petal.Rotation)
            };
            widget.Elements.Add(element);
            // Każdy płatek kołysze się w granicach widgeta, bo poza nimi zostałby obcięty.
            var side = petal.X > size.Width / 2 ? -1 : 1;
            var fall = petal.Y > size.Height / 2 ? -30 : 30;
            widget.Animations.Add(new AnimationConfig
            {
                Kind = AnimationKind.Motion, ElementId = element.Id, DurationSeconds = petal.Seconds,
                PathData = FormattableString.Invariant($"M0 0 C{side * 34} {fall * 0.2} {side * -8} {fall * 0.7} {side * 26} {fall}")
            });
            widget.Animations.Add(new AnimationConfig
            {
                Kind = AnimationKind.ElementChange, Change = ElementChange.Rotation, ElementId = element.Id,
                DurationSeconds = petal.Seconds, RotationDegrees = side * 200
            });
        }

        return widget;
    }

    private static WidgetDefinition CreateGlassClock()
    {
        var widget = CreateGlass("Szklany zegar", new Size(230, 230), new ShapeConfig { Kind = ShapeKind.Ellipse });
        widget.Clock = new ClockConfig
        {
            Style = ClockStyle.Analog, DialMarks = DialMarks.RomanNumbers, FontFamily = TitleFont, FontWeight = 400,
            Color = Cream, MarksColor = Gold, SecondHandColor = Pink
        };
        return widget;
    }

    private static WidgetDefinition CreateGlassDate()
    {
        var size = new Size(260, 64);
        var widget = CreateGlass("Data", size, new ShapeConfig { CornerRadius = 32 });
        widget.Clock = new ClockConfig { Format = "d MMMM", FontFamily = TitleFont, FontWeight = 400, Color = Cream };
        widget.Elements = [CreateClockElement(widget.Clock, new Rect(28, 17, 204, 30), size)];
        return widget;
    }

    private static WidgetDefinition CreateGlass(string name, Size size, ShapeConfig shape)
    {
        shape.BorderColor = "#80FFFFFF";
        shape.BorderThickness = 1.5;
        return new WidgetDefinition
        {
            Name = name,
            Type = WidgetType.ClockImage,
            WidthDip = size.Width,
            HeightDip = size.Height,
            Shape = shape,
            HasBackgroundColor = false,
            Effect = ImageEffect.LiquidGlass,
            EffectScope = EffectScope.Background,
            EffectStrength = 0.35
        };
    }

    private static WidgetDefinition CreateCard(string name, Size size) => new()
    {
        Name = name, WidthDip = size.Width, HeightDip = size.Height, Shape = new ShapeConfig { CornerRadius = 22, HasShadow = true }
    };

    private static WidgetElement CreateImage(AssetStorageService assets, string file) =>
        new() { ImageFileName = SaveImage(assets, file), SourceName = file };

    private static WidgetElement CreateImage(AssetStorageService assets, string file, Rect area, Size size)
    {
        var element = CreateImage(assets, file);
        element.Frame = ElementLayout.ToFrame(area, size);
        element.IsBackground = false;
        return element;
    }

    /// <summary>Zegar wpisany w podany obszar bez zniekształcenia.</summary>
    private static WidgetElement CreateClockElement(ClockConfig clock, Rect area, Size size) => new()
    {
        Kind = ElementKind.Content,
        Frame = ElementLayout.ToFrame(ElementLayout.Fit(ClockFace.Create(clock).AspectRatio, area, isCovering: false), size)
    };

    private static AnimationConfig CreateScale(WidgetElement element, double scale, double seconds, EasingCurve curve) => new()
    {
        Kind = AnimationKind.ElementChange, Change = ElementChange.Scale, ElementId = element.Id, TargetScale = scale,
        DurationSeconds = seconds, Curve = curve
    };

    private static AnimationConfig CreateFade(WidgetElement element, double opacity, double seconds) => new()
    {
        Kind = AnimationKind.ElementChange, Change = ElementChange.Opacity, ElementId = element.Id, TargetOpacity = opacity,
        DurationSeconds = seconds
    };

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private static string SaveImage(AssetStorageService assets, string name) => DemoLayout.SaveImage(assets, name);
}
