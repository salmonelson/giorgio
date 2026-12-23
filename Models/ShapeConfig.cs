namespace Giorgio.Models;

public sealed class ShapeConfig
{
    public ShapeKind Kind { get; set; } = ShapeKind.Rectangle;

    /// <summary>Nazwa pliku w katalogu assets\shapes (bez ścieżki).</summary>
    public string? SvgFileName { get; set; }

    public double CornerRadius { get; set; } = 16;
    public int PolygonSides { get; set; } = 6;
    public int StarPoints { get; set; } = 5;

    /// <summary>Promień wewnętrzny gwiazdy jako ułamek zewnętrznego (0..1).</summary>
    public double StarInnerRadiusRatio { get; set; } = 0.5;
    public double RotationDegrees { get; set; }

    /// <summary>Zawartość atrybutu "d" dla <see cref="ShapeKind.CustomPath"/>.</summary>
    public string? PathData { get; set; }

    /// <summary>
    /// Rozmiar płótna, na którym narysowano ścieżkę. Dzięki niemu przesunięcie jednego punktu nie zmienia skali
    /// pozostałych. Null oznacza ścieżkę dopasowaną do widgeta według jej krawędzi.
    /// </summary>
    public double? PathWidth { get; set; }
    public double? PathHeight { get; set; }

    /// <summary>
    /// Z czego powstała edytowana ścieżka. Figurę z kreatora odtwarzamy z jej parametrów, a pozostałe kształty
    /// z <see cref="OriginPathData"/>. Null, gdy tego nie zapisano.
    /// </summary>
    public ShapeKind? PathOrigin { get; set; }
    public string? OriginPathData { get; set; }

    /// <summary>Kolor obramowania w formacie #AARRGGBB.</summary>
    public string BorderColor { get; set; } = "#FFFFFFFF";

    /// <summary>Dobiera kolor obramowania do obrazka; <see cref="BorderColor"/> zostaje na wypadek jego braku.</summary>
    public bool AutoBorderColor { get; set; }
    public double BorderThickness { get; set; }
    public bool HasShadow { get; set; }

    /// <summary>Używa OpacityMask zamiast samego Clip (SVG z gradientami lub maskami alfa).</summary>
    public bool UseOpacityMask { get; set; }
}
