using System.Windows;
using System.Windows.Media;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Przelicza ramki elementów na współrzędne widgeta. Wspólne dla pulpitu i edytora.</summary>
public static class ElementLayout
{
    public static Rect ToRect(ElementFrame frame, Size parent) =>
        new(frame.X * parent.Width, frame.Y * parent.Height, frame.Width * parent.Width, frame.Height * parent.Height);

    public static ElementFrame ToFrame(Rect rect, Size parent, double rotation = 0) => new ElementFrame(
        rect.X / parent.Width, rect.Y / parent.Height, rect.Width / parent.Width, rect.Height / parent.Height, rotation).Normalize();

    /// <returns>Przekształcenie współrzędnych liczonych od lewego górnego rogu elementu na współrzędne rodzica.</returns>
    public static Matrix GetMatrix(ElementFrame frame, Size parent)
    {
        var rect = ToRect(frame, parent);
        var matrix = Matrix.Identity;
        matrix.RotateAt(frame.Rotation, rect.Width / 2, rect.Height / 2);
        matrix.Translate(rect.X, rect.Y);
        return matrix;
    }

    /// <summary>Prostokąt o podanych proporcjach (szerokość / wysokość), wyśrodkowany w obszarze.</summary>
    /// <param name="isCovering">Wypełnia cały obszar i może wystawać poza niego; w przeciwnym razie mieści się w środku.</param>
    public static Rect Fit(double aspectRatio, Rect area, bool isCovering)
    {
        var isWidthLeading = aspectRatio > area.Width / area.Height != isCovering;
        var width = isWidthLeading ? area.Width : area.Height * aspectRatio;
        var height = width / aspectRatio;
        return new Rect(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }

    /// <summary>Miejsce listy, kalendarza lub odtwarzacza, dopóki użytkownik nie ułoży ich sam.</summary>
    /// <param name="shape">Kształt wpisany w rozmiar widgeta.</param>
    public static Rect ArrangeContent(WidgetType type, Geometry shape)
    {
        var area = GetLargestFit(shape, shape.Bounds, largestScale: 1, box => new RectangleGeometry(box));
        if (type != WidgetType.MediaPlayer)
            return area;
        area.Inflate(-area.Width * 0.03, -area.Height * 0.03);
        return Fit(MediaLayout.GetAspectRatio(MediaLayout.IsWide(area.Size)), area, isCovering: false);
    }

    /// <summary>Zmniejsza prostokąt względem środka, aż podana figura zmieści się w kształcie i nic nie zostanie obcięte.</summary>
    public static Rect GetLargestFit(Geometry shape, Rect area, double largestScale, Func<Rect, Geometry> createFigure)
    {
        const double step = 0.04;
        const double smallest = 0.4;
        var scale = largestScale;
        Rect box;
        do
        {
            box = Rect.Inflate(area, -area.Width * (1 - scale) / 2, -area.Height * (1 - scale) / 2);
            scale -= step;
        }
        while (scale > smallest && !shape.FillContains(createFigure(box), 0.5, ToleranceType.Absolute));
        return box;
    }
}
