using System.Windows;
using System.Windows.Media;

namespace Giorgio.Services;

/// <summary>Ścieżka ruchu elementu, przeliczona na konkretny rozmiar widgeta.</summary>
public sealed class MotionPath
{
    /// <summary>Ścieżka jest zapisana w procentach rozmiaru widgeta.</summary>
    public const double UnitsPerWidget = 100;

    private readonly PathGeometry _geometry;

    private readonly double _length;

    private MotionPath(PathGeometry geometry)
    {
        _geometry = geometry;
        var previous = geometry.Figures[0].StartPoint;
        foreach (var segment in geometry.Figures[0].Segments)
        {
            var points = segment switch
            {
                PolyLineSegment lines => lines.Points,
                LineSegment line => [line.Point],
                _ => new PointCollection()
            };
            foreach (var point in points)
            {
                _length += (point - previous).Length;
                previous = point;
            }
        }
    }

    /// <returns>Null, gdy zapis ścieżki jest niepoprawny albo ma ona zerową długość; element pozostaje wtedy na miejscu.</returns>
    public static MotionPath? Create(string pathData, Size widgetSize)
    {
        if (Parse(pathData) is not { } outline)
            return null;
        // Skalujemy przed pomiarem długości, bo inaczej w podłużnym widgecie tempo zależałoby od kierunku.
        var scaled = outline.Clone();
        scaled.Transform = new ScaleTransform(widgetSize.Width / UnitsPerWidget, widgetSize.Height / UnitsPerWidget);
        var geometry = scaled.GetFlattenedPathGeometry(0.1, ToleranceType.Absolute);
        if (geometry.Figures.Count == 0)
            return null;
        geometry.Freeze();
        var path = new MotionPath(geometry);
        // Dla linii bez długości WPF nie potrafi wyznaczyć punktu i rzuca wyjątek.
        return path._length > 1e-6 ? path : null;
    }

    public static Geometry? Parse(string pathData)
    {
        try
        {
            return Geometry.Parse(pathData);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <param name="progress">
    /// Przebyta część długości ścieżki. Poza zakresem 0..1 element porusza się dalej po prostej, w kierunku końca linii.
    /// </param>
    /// <returns>Przesunięcie względem miejsca, w którym element stoi na co dzień.</returns>
    public Vector GetOffset(double progress)
    {
        var start = _geometry.Figures[0].StartPoint;
        var nearest = Math.Clamp(progress, 0, 1);
        _geometry.GetPointAtFractionLength(nearest, out var point, out var tangent);
        var direction = (Vector)tangent;
        if (progress != nearest && direction.Length > 1e-9)
            direction.Normalize();
        var offset = point - start + (progress - nearest) * _length * direction;
        return double.IsFinite(offset.X) && double.IsFinite(offset.Y) ? offset : default;
    }
}
