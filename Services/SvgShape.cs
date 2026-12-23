using System.Windows;
using System.Windows.Media;

namespace Giorgio.Services;

/// <summary>Kształt wczytany z SVG. Obiekty są zamrożone, więc można ich używać z dowolnego wątku.</summary>
/// <param name="canvas">Obszar dopasowywany do widgeta; bez niego jest to prostokąt opisany na konturze.</param>
public sealed class SvgShape(Geometry geometry, Drawing drawing, Rect? canvas = null)
{
    /// <summary>Kontur w układzie współrzędnych pliku SVG.</summary>
    public Geometry Geometry { get; } = geometry;

    private readonly Rect _canvas = canvas ?? geometry.Bounds;

    public double AspectRatio => _canvas.Width / _canvas.Height;

    /// <summary>Kontur wpisany w podany rozmiar (wyśrodkowany, z zachowaniem proporcji), gotowy do użycia jako Clip.</summary>
    public Geometry CreateClip(Size size)
    {
        var bounds = _canvas;
        var scale = Math.Min(size.Width / bounds.Width, size.Height / bounds.Height);

        var matrix = GetMatrix(Geometry);
        matrix.Translate(-bounds.X, -bounds.Y);
        matrix.Scale(scale, scale);
        matrix.Translate((size.Width - bounds.Width * scale) / 2, (size.Height - bounds.Height * scale) / 2);

        var clip = Geometry.Clone();
        clip.Transform = new MatrixTransform(matrix);
        clip.Freeze();
        return clip;
    }

    /// <summary>Maska z przezroczystością rysunku SVG, dopasowana tak samo jak <see cref="CreateClip"/>.</summary>
    public Brush CreateOpacityMask(Size size)
    {
        var brush = new DrawingBrush(drawing)
        {
            Viewbox = _canvas,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(size),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Uniform
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Wynik Geometry.Combine ma Transform równe null, mimo że typ tego nie zapowiada.</summary>
    internal static Matrix GetMatrix(Geometry geometry) => geometry.Transform?.Value ?? Matrix.Identity;
}
