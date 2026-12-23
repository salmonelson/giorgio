using System.Globalization;
using System.Windows;
using System.Xml.Linq;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Tworzy treść plików SVG dla figur z kreatora kształtów.</summary>
public static class SvgShapeGenerator
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    public static string Generate(ShapeConfig shape, Size size)
    {
        var (width, height) = (size.Width, size.Height);
        var element = shape.Kind switch
        {
            ShapeKind.Rectangle => CreateRectangle(width, height, shape.CornerRadius),
            ShapeKind.Ellipse => new XElement(Svg + "ellipse",
                Number("cx", width / 2), Number("cy", height / 2),
                Number("rx", width / 2), Number("ry", height / 2)),
            ShapeKind.Polygon => CreatePolygon(size, Math.Clamp(shape.PolygonSides, 3, 64), 1, shape.RotationDegrees),
            ShapeKind.Star => CreatePolygon(size, Math.Clamp(shape.StarPoints, 3, 64) * 2,
                Math.Clamp(shape.StarInnerRadiusRatio, 0.05, 1), shape.RotationDegrees),
            _ => throw new ArgumentException($"Kreator nie obsługuje kształtu {shape.Kind}.", nameof(shape))
        };
        return CreateDocument(element, new Rect(size));
    }

    public static string GeneratePath(string pathData, Rect viewBox) =>
        CreateDocument(new XElement(Svg + "path", new XAttribute("d", pathData)), viewBox);

    private static XElement CreateRectangle(double width, double height, double cornerRadius)
    {
        var radius = Math.Clamp(cornerRadius, 0, Math.Min(width, height) / 2);
        return new XElement(Svg + "rect",
            Number("width", width), Number("height", height), Number("rx", radius), Number("ry", radius));
    }

    /// <summary>Wierzchołki na okręgu, zaczynając od góry; co drugi na promieniu wewnętrznym (gwiazda).</summary>
    private static XElement CreatePolygon(Size size, int vertexCount, double alternateRadiusRatio, double rotationDegrees)
    {
        var radius = Math.Min(size.Width, size.Height) / 2;
        var points = Enumerable.Range(0, vertexCount).Select(index =>
        {
            var angle = (rotationDegrees - 90) * Math.PI / 180 + 2 * Math.PI * index / vertexCount;
            var distance = index % 2 == 0 ? radius : radius * alternateRadiusRatio;
            return $"{Format(size.Width / 2 + distance * Math.Cos(angle))},{Format(size.Height / 2 + distance * Math.Sin(angle))}";
        });
        return new XElement(Svg + "polygon", new XAttribute("points", string.Join(' ', points)));
    }

    private static string CreateDocument(XElement shape, Rect viewBox)
    {
        shape.SetAttributeValue("fill", "#000000");
        return new XElement(Svg + "svg",
            Number("width", viewBox.Width),
            Number("height", viewBox.Height),
            new XAttribute("viewBox",
                $"{Format(viewBox.X)} {Format(viewBox.Y)} {Format(viewBox.Width)} {Format(viewBox.Height)}"),
            shape).ToString();
    }

    private static XAttribute Number(string name, double value) => new(name, Format(value));

    // Kultura niezmienna: w polskich ustawieniach przecinek dziesiętny zepsułby plik.
    private static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
