using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Giorgio.Services;

/// <summary>Wybiera charakterystyczne kolory obrazów. Obrazy muszą być zamrożone; można wywoływać z dowolnego wątku.</summary>
public static class PaletteExtractor
{
    private const int SampleSize = 96;
    private const int MinDistance = 48;

    /// <summary>Jasność, przy której kontrast z czernią i z bielą jest taki sam.</summary>
    private const double LightLuminance = 0.18;

    /// <returns>Najwyżej <paramref name="count"/> różnych kolorów, od najbardziej charakterystycznego.</returns>
    public static IReadOnlyList<Color> Extract(IEnumerable<BitmapSource> images, int count)
    {
        // Każdy obraz ma ten sam wpływ, niezależnie od rozmiaru.
        var bins = new Dictionary<int, Bin>();
        foreach (var image in images)
        {
            var pixels = ReadSample(image);
            var weight = 1.0 / Math.Max(1, pixels.Length / 4);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128)
                    continue;
                var key = (pixels[i + 2] >> 4 << 8) | (pixels[i + 1] >> 4 << 4) | (pixels[i] >> 4);
                if (!bins.TryGetValue(key, out var bin))
                    bins[key] = bin = new Bin();
                bin.Add(pixels[i + 2], pixels[i + 1], pixels[i], weight);
            }
        }

        var candidates = bins.Values
            .Select(bin => (Color: bin.Average, Score: Math.Sqrt(bin.Weight) * (0.25 + GetVividness(bin.Average))))
            .OrderByDescending(candidate => candidate.Score)
            .Select(candidate => candidate.Color);
        var result = new List<Color>();
        foreach (var color in candidates)
        {
            if (result.TrueForAll(chosen => GetDistance(chosen, color) >= MinDistance))
                result.Add(color);
            if (result.Count == count)
                break;
        }

        return result;
    }

    public static Color? FindDominant(BitmapSource image) => Extract([image], 1) is [var color] ? color : null;

    /// <summary>Przyciemnia albo rozjaśnia tło tylko na tyle, żeby tekst był na nim czytelny.</summary>
    public static Color AdaptToText(Color background, Color text)
    {
        const double minContrast = 4.5; // Zalecenie WCAG dla zwykłego tekstu.
        const int steps = 20;
        var target = IsLight(text) ? Colors.Black : Colors.White;
        for (var i = 0; i < steps; i++)
        {
            var amount = (double)i / steps;
            byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
            var color = Color.FromRgb(Mix(background.R, target.R), Mix(background.G, target.G), Mix(background.B, target.B));
            var (first, second) = (GetLuminance(color) + 0.05, GetLuminance(text) + 0.05);
            if (Math.Max(first, second) / Math.Min(first, second) >= minContrast)
                return color;
        }

        return target;
    }

    /// <summary>Czy na tym kolorze czytelniejsza jest czerń niż biel.</summary>
    public static bool IsLight(Color color) => GetLuminance(color) > LightLuminance;

    private static double GetLuminance(Color color)
    {
        static double Linearize(byte value) =>
            value / 255.0 is var channel && channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        return 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
    }

    private static byte[] ReadSample(BitmapSource image)
    {
        var scale = Math.Min(1, SampleSize / (double)Math.Max(image.PixelWidth, image.PixelHeight));
        BitmapSource sample = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
        sample = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[sample.PixelWidth * sample.PixelHeight * 4];
        sample.CopyPixels(pixels, sample.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>Nasycenie pomnożone przez jasność: czerń i szarości nie wygrywają z kolorem.</summary>
    private static double GetVividness(Color color) =>
        (Math.Max(color.R, Math.Max(color.G, color.B)) - Math.Min(color.R, Math.Min(color.G, color.B))) / 255.0;

    private static double GetDistance(Color a, Color b) =>
        Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    private sealed class Bin
    {
        private double _red, _green, _blue;

        public double Weight { get; private set; }

        public Color Average => Color.FromRgb(
            (byte)Math.Round(_red / Weight), (byte)Math.Round(_green / Weight), (byte)Math.Round(_blue / Weight));

        public void Add(byte red, byte green, byte blue, double weight)
        {
            _red += red * weight;
            _green += green * weight;
            _blue += blue * weight;
            Weight += weight;
        }
    }
}
