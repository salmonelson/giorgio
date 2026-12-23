using System.Windows.Media;

namespace Giorgio.Services;

public static class BrushParser
{
    public static bool IsValid(string? color) => TryParse(color) is not null;

    /// <returns>Zamrożony pędzel; kolor zastępczy, gdy tekst z konfiguracji jest niepoprawny.</returns>
    public static SolidColorBrush Parse(string? color, Color fallback)
    {
        var brush = new SolidColorBrush(TryParse(color) ?? fallback);
        brush.Freeze();
        return brush;
    }

    public static Color? TryParse(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
            return null;

        try
        {
            return ColorConverter.ConvertFromString(color) as Color?;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or IOException or UriFormatException)
        {
            // Oprócz FormatException konwerter zgłasza błędy adresu dla tekstów w rodzaju „ContextColor …”.
            return null;
        }
    }
}
