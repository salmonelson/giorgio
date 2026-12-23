namespace Giorgio.Models;

/// <summary>Zmiana wyglądu widgeta lub jego elementu, uruchamiana myszą i zawsze cofana.</summary>
public sealed class AnimationConfig
{
    public const double MinDurationSeconds = 0.1;
    public const double MaxDurationSeconds = 10;
    public const double MinHoldSeconds = 0;
    public const double MaxHoldSeconds = 3600;
    public const double MaxScale = 5;
    public const double MaxRotation = 3600;

    /// <summary>Pozioma linia w prawo: najprostsza ścieżka, od której zaczyna się edycja.</summary>
    public const string DefaultPathData = "M0 0 L30 0";

    public Guid Id { get; set; } = Guid.NewGuid();
    public AnimationTrigger Trigger { get; set; } = AnimationTrigger.Hover;
    public AnimationKind Kind { get; set; } = AnimationKind.WidgetEffect;

    /// <summary>Czas zmiany w jedną stronę; powrót trwa tyle samo.</summary>
    public double DurationSeconds { get; set; } = 0.5;

    /// <summary>Po jakim czasie od zakończenia zmiany wraca animacja uruchomiona kliknięciem.</summary>
    public double HoldSeconds { get; set; } = 3;

    /// <summary>Tempo zmiany.</summary>
    public EasingCurve Curve { get; set; } = EasingCurve.Smooth;

    /// <summary>Tempo powrotu, gdy różni się od <see cref="Curve"/>.</summary>
    public EasingCurve ReturnCurve { get; set; } = EasingCurve.Smooth;
    public bool HasSameCurves { get; set; } = true;

    // --- AnimationKind.WidgetEffect ---

    /// <summary>Efekt docelowy. <see cref="ImageEffect.None"/> oznacza zanik efektu, który widget ma na stałe.</summary>
    public ImageEffect Effect { get; set; } = ImageEffect.Blur;
    public double EffectStrength { get; set; } = 0.4;

    // --- Animacje jednego elementu ---

    public Guid? ElementId { get; set; }

    /// <summary>
    /// Ścieżka ruchu jako atrybut „d”, liczona od środka elementu w procentach rozmiaru widgeta,
    /// dzięki czemu przesunięcie elementu lub zmiana rozmiaru widgeta jej nie psują.
    /// </summary>
    public string PathData { get; set; } = DefaultPathData;

    public ElementChange Change { get; set; } = ElementChange.Opacity;
    public double TargetOpacity { get; set; } = 0.2;

    /// <summary>Siła rozmycia, 0..1.</summary>
    public double BlurStrength { get; set; } = 0.3;
    public double TargetScale { get; set; } = 1.2;
    public double RotationDegrees { get; set; } = 90;
}
