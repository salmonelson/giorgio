using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Kontur napisu, skalowany bez zniekształceń do ramki elementu.</summary>
public sealed class TextLayout
{
    private const double FontSize = 100;

    private readonly Geometry _outline;
    private readonly Brush _brush;
    private readonly TextPlacement _alignment;

    public TextLayout(TextConfig config)
    {
        var text = new FormattedText(
            config.Value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            FontCatalog.FindTypeface(config.FontFamily, config.FontWeight), FontSize, Brushes.Black, pixelsPerDip: 1);
        // Pusty napis też musi mieć ramkę, którą da się złapać.
        Size = new Size(Math.Max(FontSize / 2, text.WidthIncludingTrailingWhitespace), Math.Max(FontSize / 2, text.Height));
        // Wyrównanie wierszy względem siebie działa tylko przy podanej szerokości; zapas chroni przed zawinięciem.
        text.MaxTextWidth = Size.Width + 1;
        text.TextAlignment = config.Alignment switch
        {
            TextPlacement.Left => TextAlignment.Left,
            TextPlacement.Right => TextAlignment.Right,
            _ => TextAlignment.Center
        };
        _outline = text.BuildGeometry(default) ?? Geometry.Empty;
        _outline.Freeze();
        _brush = BrushParser.Parse(config.Color, Colors.White);
        _alignment = config.Alignment;
    }

    /// <summary>Rozmiar napisu przy umownej wielkości pisma.</summary>
    public Size Size { get; }
    public double AspectRatio => Size.Width / Size.Height;

    public void Draw(DrawingContext context, Size area)
    {
        var scale = Math.Min(area.Width / Size.Width, area.Height / Size.Height);
        var space = area.Width - Size.Width * scale;
        var left = _alignment switch
        {
            TextPlacement.Left => 0,
            TextPlacement.Right => space,
            _ => space / 2
        };
        context.PushTransform(new MatrixTransform(scale, 0, 0, scale, left, (area.Height - Size.Height * scale) / 2));
        context.DrawGeometry(_brush, null, _outline);
        context.Pop();
    }
}
