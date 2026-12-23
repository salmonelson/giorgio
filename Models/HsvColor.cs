using System.Windows.Media;

namespace Giorgio.Models;

/// <param name="Hue">Odcień, 0..360.</param>
/// <param name="Saturation">Nasycenie, 0..1.</param>
/// <param name="Value">Jasność, 0..1.</param>
public readonly record struct HsvColor(double Hue, double Saturation, double Value)
{
    public static HsvColor FromColor(Color color)
    {
        double red = color.R / 255.0, green = color.G / 255.0, blue = color.B / 255.0;
        var max = Math.Max(red, Math.Max(green, blue));
        var range = max - Math.Min(red, Math.Min(green, blue));
        var hue = range == 0 ? 0
            : max == red ? 60 * ((green - blue) / range)
            : max == green ? 60 * ((blue - red) / range + 2)
            : 60 * ((red - green) / range + 4);
        return new HsvColor(hue < 0 ? hue + 360 : hue, max == 0 ? 0 : range / max, max);
    }

    public Color ToColor(byte alpha = 255)
    {
        var (hue, saturation, value) = this;
        byte Channel(double n)
        {
            var k = (n + hue / 60) % 6;
            return (byte)Math.Round(255 * (value - value * saturation * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k)))));
        }

        return Color.FromArgb(alpha, Channel(5), Channel(3), Channel(1));
    }
}
