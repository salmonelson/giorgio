using System.Windows;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>
/// Prosty layout pokazujący możliwości bieżącej wersji oraz ozdobny (<see cref="VentoAureoLayout"/>). Pojawiają się przy pierwszym uruchomieniu i zamiast
/// layoutów ze starszej wersji. Nie zależy od niczego, czego mogłoby nie być na danym komputerze.
/// </summary>
public static class DemoLayout
{
    // Prawa strona ekranu: ikony pulpitu stoją zwykle po lewej.
    private const double Left = 0.68;

    public static AppConfig Create(AssetStorageService assets, Logger logger)
    {
        var config = AppConfig.CreateDefault();
        var profile = config.Profiles[0];
        var workArea = SystemParameters.WorkArea.Size;
        // Na liniach siatki, żeby przesunięty widget dało się odstawić na miejsce.
        double Align(double fraction, double length) => Math.Round(fraction * length / profile.GridSizeDip) * profile.GridSizeDip / length;
        void Add(WidgetDefinition widget, double left, double top)
        {
            profile.Widgets.Add(widget);
            profile.Placements.Add(new WidgetPlacement
            {
                WidgetId = widget.Id, AnchorLeft = Align(left, workArea.Width), AnchorTop = Align(top, workArea.Height),
                WidthDip = widget.WidthDip, HeightDip = widget.HeightDip
            });
        }

        Add(CreateClock(), Left, 0.07);
        try
        {
            Add(CreateLandscape(SaveImage(assets, "landscape.png"), SaveImage(assets, "sun.png")), Left, 0.32);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Bez miejsca na dysku aplikacja nadal ma się uruchomić.
            logger.Error("Nie udało się przygotować obrazków layoutu pokazowego.", ex);
        }

        Add(CreateDial(), Left, 0.68);
        try
        {
            var decorative = VentoAureoLayout.Create(assets, workArea);
            config.Profiles.Add(decorative);
            config.ActiveProfileId = decorative.Id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Error("Nie udało się przygotować ozdobnego layoutu.", ex);
        }

        return config;
    }

    /// <summary>Szklany zegar, z którego po najechaniu znika szkło.</summary>
    private static WidgetDefinition CreateClock() => new()
    {
        Name = "Zegar",
        Type = WidgetType.ClockImage,
        WidthDip = 320,
        HeightDip = 120,
        Shape = new ShapeConfig { CornerRadius = 28 },
        HasBackgroundColor = false,
        Effect = ImageEffect.FrostedGlass,
        EffectScope = EffectScope.Background,
        EffectStrength = 0.3,
        Elements = [new WidgetElement { Kind = ElementKind.Content }],
        Animations = [new AnimationConfig { Effect = ImageEffect.None }]
    };

    /// <summary>Słońce wędruje po niebie po najechaniu, a kliknięcie rozmywa widok.</summary>
    private static WidgetDefinition CreateLandscape(string landscape, string sun)
    {
        var sunElement = new WidgetElement
        {
            ImageFileName = sun, SourceName = "słońce.png", Frame = new ElementFrame(0.08, 0.3, 0.225, 0.36)
        };
        return new WidgetDefinition
        {
            Name = "Widok",
            WidthDip = 320,
            HeightDip = 200,
            Shape = new ShapeConfig { CornerRadius = 24, HasShadow = true },
            Elements = [new WidgetElement { ImageFileName = landscape, SourceName = "krajobraz.png" }, sunElement],
            Animations =
            [
                new AnimationConfig
                {
                    Kind = AnimationKind.Motion, ElementId = sunElement.Id, DurationSeconds = 1.6,
                    PathData = "M0 0 C12 -40 48 -40 60 0", Curve = EasingCurve.SlowEnd
                },
                new AnimationConfig { Trigger = AnimationTrigger.Click, Effect = ImageEffect.Blur, EffectStrength = 0.25, HoldSeconds = 2 }
            ]
        };
    }

    /// <summary>Tarcza, która po kliknięciu robi sprężysty obrót.</summary>
    private static WidgetDefinition CreateDial()
    {
        var clock = new WidgetElement { Kind = ElementKind.Content };
        return new WidgetDefinition
        {
            Name = "Tarcza",
            Type = WidgetType.ClockImage,
            WidthDip = 170,
            HeightDip = 170,
            Shape = new ShapeConfig { Kind = ShapeKind.Ellipse, BorderThickness = 4, BorderColor = "#FFF59E0B" },
            Clock = new ClockConfig { Style = ClockStyle.Analog },
            Elements = [clock],
            Animations =
            [
                new AnimationConfig
                {
                    Trigger = AnimationTrigger.Click, Kind = AnimationKind.ElementChange, Change = ElementChange.Rotation,
                    ElementId = clock.Id, RotationDegrees = 180, DurationSeconds = 0.9, HoldSeconds = 1, Curve = EasingCurve.Overshoot
                }
            ]
        };
    }

    /// <param name="name">Nazwa pliku z Assets\Demo.</param>
    internal static string SaveImage(AssetStorageService assets, string name)
    {
        using var stream = typeof(DemoLayout).Assembly.GetManifestResourceStream($"Demo.{name}")
            ?? throw new FileNotFoundException($"Brak zasobu {name}.");
        return assets.SaveImage(stream, Path.GetExtension(name));
    }
}
