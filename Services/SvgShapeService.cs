using System.Windows;
using System.Windows.Media;
using System.Xml;
using Giorgio.Models;
using SharpVectors.Converters;
using SharpVectors.Dom;
using SharpVectors.Renderers.Wpf;

namespace Giorgio.Services;

/// <summary>Plik SVG jest niepoprawny albo nie zawiera kształtu. Komunikat nadaje się do pokazania użytkownikowi.</summary>
public sealed class InvalidShapeException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Wczytuje SVG i wydobywa z niego jeden kontur, używany do przycinania i trafiania myszą.</summary>
public sealed class SvgShapeService
{
    private const long MaxFileSizeBytes = 10 * 1024 * 1024;
    private const int MaxElementDepth = 200;

    /// <summary>Powyżej tej liczby figur dokładne sumowanie trwałoby zbyt długo.</summary>
    private const int MaxExactUnionCount = 300;
    private const double RelativeTolerance = 0.0005;

    /// <summary>
    /// Biblioteka SVG nie jest przystosowana do pracy w wielu wątkach: wspólne tablice zapełnia przy pierwszym użyciu
    /// i gdy kilka widgetów wczytywało się naraz, zdarzało jej się odrzucić poprawny plik.
    /// </summary>
    private static readonly Lock ReaderLock = new();

    /// <exception cref="InvalidShapeException">Pliku nie da się odczytać lub nie zawiera kształtu.</exception>
    public SvgShape LoadFile(string path)
    {
        string svg;
        try
        {
            if (new FileInfo(path).Length > MaxFileSizeBytes)
                throw new InvalidShapeException("Plik SVG jest za duży (limit to 10 MB).");
            svg = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidShapeException("Nie można odczytać pliku SVG.", ex);
        }

        return LoadText(svg);
    }

    /// <exception cref="InvalidShapeException">Tekst nie jest poprawnym SVG lub nie zawiera kształtu.</exception>
    public SvgShape LoadText(string svg)
    {
        ValidateXml(svg);

        DrawingGroup? drawing;
        try
        {
            var settings = new WpfDrawingSettings
            {
                IncludeRuntime = false,
                TextAsGeometry = true,
                // Kształt nie może pobierać niczego z sieci ani z dysku.
                ExternalResourcesAccessMode = ExternalResourcesAccessModes.Ignore
            };
            lock (ReaderLock)
            {
                using var svgReader = new FileSvgReader(settings);
                using var textReader = new StringReader(svg);
                drawing = svgReader.Read(textReader);
            }
        }
        catch (Exception ex)
        {
            // Biblioteka zgłasza dla błędnych plików bardzo różne typy wyjątków.
            throw new InvalidShapeException("Nie udało się przetworzyć pliku SVG.", ex);
        }

        var outline = drawing is null ? null : GetOutline(drawing);
        if (outline is null || !IsUsable(outline.Bounds))
            throw new InvalidShapeException("Plik SVG nie zawiera widocznego kształtu.");

        outline.Freeze();
        drawing!.Freeze();
        return new SvgShape(outline, drawing);
    }

    /// <summary>
    /// Wczytuje ścieżkę z kreatora. Omija bibliotekę SVG: przycina ona rysunek do jego strony i przesuwa go do środka,
    /// więc krzywa wychodząca poza widget rozjeżdżałaby się z edytowanym konturem.
    /// </summary>
    /// <exception cref="InvalidShapeException">Ścieżka jest niepoprawna albo niczego nie ogranicza.</exception>
    public SvgShape LoadPath(ShapeConfig shape)
    {
        var pathData = GetValidPath(shape);
        Geometry outline;
        try
        {
            // F1, bo w SVG nakładające się części są domyślnie wypełniane.
            outline = Geometry.Parse("F1 " + pathData);
        }
        catch (FormatException)
        {
            // WPF nie rozumie kilku rzadkich, choć poprawnych zapisów. Strona jest ogromna, żeby niczego nie obciąć.
            return LoadText(SvgShapeGenerator.GeneratePath(pathData, new Rect(-1e5, -1e5, 2e5, 2e5)));
        }

        if (!IsUsable(outline.Bounds))
            throw new InvalidShapeException("Ta ścieżka nie tworzy widocznego kształtu.");
        outline.Freeze();
        var drawing = new GeometryDrawing(Brushes.Black, null, outline);
        drawing.Freeze();
        return new SvgShape(outline, drawing, GetCanvas(shape));
    }

    /// <returns>Płótno ścieżki edytowanej punktami; null dla pozostałych kształtów.</returns>
    public static Rect? GetCanvas(ShapeConfig shape) =>
        shape is { Kind: ShapeKind.CustomPath, PathWidth: { } width, PathHeight: { } height } ? new Rect(0, 0, width, height) : null;

    /// <summary>Generuje plik SVG dla figury z kreatora i sprawdza, że da się go wczytać.</summary>
    /// <exception cref="InvalidShapeException">Wpisana ścieżka jest niepoprawna.</exception>
    public string CreateSvg(ShapeConfig shape, Size size)
    {
        if (shape.Kind != ShapeKind.CustomPath)
            return SvgShapeGenerator.Generate(shape, size);

        // Rozmiar wpisanej ścieżki jest znany dopiero po wczytaniu, a poprawny plik powinien mieć viewBox.
        var pathData = GetValidPath(shape);
        return SvgShapeGenerator.GeneratePath(pathData, GetCanvas(shape) ?? LoadPath(shape).Geometry.Bounds);
    }

    private static string GetValidPath(ShapeConfig shape)
    {
        var pathData = shape.PathData?.Trim() ?? "";
        return SvgPathValidator.FindError(pathData) is { } error ? throw new InvalidShapeException(error) : pathData;
    }

    private static void ValidateXml(string svg)
    {
        var settings = new XmlReaderSettings
        {
            // Programy graficzne dodają DOCTYPE z encjami, więc nie można go zabronić; ograniczamy rozwijanie.
            DtdProcessing = DtdProcessing.Parse,
            XmlResolver = null,
            MaxCharactersFromEntities = 1_000_000
        };

        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), settings);
            reader.MoveToContent();
            if (reader.LocalName != "svg")
                throw new InvalidShapeException("To nie jest plik SVG.");

            while (reader.Read())
            {
                // Rekurencja przy bardzo głębokim zagnieżdżeniu przepełniłaby stos, czego nie da się przechwycić.
                if (reader.Depth > MaxElementDepth)
                    throw new InvalidShapeException("Plik SVG ma zbyt głęboko zagnieżdżone elementy.");
            }
        }
        catch (XmlException ex)
        {
            throw new InvalidShapeException($"Plik SVG zawiera błąd składni w wierszu {ex.LineNumber}.", ex);
        }
    }

    private static Geometry? GetOutline(Drawing drawing) => drawing switch
    {
        DrawingGroup group => GetGroupOutline(group),
        GeometryDrawing { Geometry: not null } shape => GetShapeOutline(shape),
        GlyphRunDrawing { GlyphRun: not null } text => text.GlyphRun.BuildGeometry(),
        ImageDrawing image => new RectangleGeometry(image.Rect),
        _ => null
    };

    private static Geometry? GetGroupOutline(DrawingGroup group)
    {
        if (group.Opacity <= 0)
            return null;

        var outline = Union([.. group.Children.Select(GetOutline).OfType<Geometry>()]);
        if (outline is null)
            return null;

        // Zwykle to tylko prostokąt całej strony. Pominięcie go zachowuje dokładne krzywe.
        if (group.ClipGeometry is { } clip && !(clip is RectangleGeometry && clip.Bounds.Contains(outline.Bounds)))
            outline = Combine(outline, clip, GeometryCombineMode.Intersect);

        if (group.Transform is { } transform && !transform.Value.IsIdentity)
        {
            outline = outline.Clone();
            outline.Transform = new MatrixTransform(SvgShape.GetMatrix(outline) * transform.Value);
        }

        return outline;
    }

    private static Geometry? GetShapeOutline(GeometryDrawing shape)
    {
        var hasFill = IsVisible(shape.Brush);
        var hasStroke = shape.Pen is { Thickness: > 0 } pen && IsVisible(pen.Brush);

        var parts = new List<Geometry>();
        if (hasFill)
            parts.Add(shape.Geometry);
        if (hasStroke)
            parts.Add(shape.Geometry.GetWidenedPathGeometry(shape.Pen, RelativeTolerance, ToleranceType.Relative));
        return Union(parts);
    }

    private static bool IsVisible(Brush? brush) =>
        brush is { Opacity: > 0 } and not SolidColorBrush { Color.A: 0 };

    private static Geometry? Union(List<Geometry> parts)
    {
        parts.RemoveAll(part => part.IsEmpty());
        if (parts.Count == 0)
            return null;

        if (parts.Count > MaxExactUnionCount)
            return new GeometryGroup { FillRule = FillRule.Nonzero, Children = [.. parts] };

        return parts.Aggregate((left, right) => Combine(left, right, GeometryCombineMode.Union));
    }

    // Domyślna tolerancja (0,25 jednostki) jest za gruba dla ikon rysowanych na siatce 24x24.
    private static PathGeometry Combine(Geometry left, Geometry right, GeometryCombineMode mode) =>
        Geometry.Combine(left, right, mode, null, RelativeTolerance, ToleranceType.Relative);

    private static bool IsUsable(Rect bounds) =>
        !bounds.IsEmpty
        && double.IsFinite(bounds.X) && double.IsFinite(bounds.Y)
        && double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height)
        && bounds is { Width: > 0, Height: > 0 };
}
