using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Giorgio.Services;

/// <summary>
/// Spotify przekazuje systemowi okładkę na przezroczystym tle, z własnym logo pod spodem.
/// </summary>
public static class SpotifyCover
{
    private const byte AlmostOpaque = 250;

    /// <summary>Tyle pikseli różnicy między bokami okładki bierze się z wygładzonych krawędzi.</summary>
    private const int EdgeTolerance = 3;

    /// <returns>Sama okładka albo ten sam obrazek, gdy nie ma na nim dopisanego logo.</returns>
    public static BitmapSource RemoveLogo(BitmapSource image)
    {
        var (width, height) = (image.PixelWidth, image.PixelHeight);
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        bool IsOpaque(int x, int y) => pixels[y * stride + x * 4 + 3] >= AlmostOpaque;

        // Okładka jest nieprzezroczystym kwadratem na środku, przy górnej krawędzi. Wymiary mierzymy,
        // bo mogą się zmienić razem z wersją Spotify.
        var (centerX, probeY) = (width / 2, height / 4);
        if (!IsOpaque(centerX, probeY))
            return image;
        var (left, right, top, bottom) = (centerX, centerX, probeY, probeY);
        while (left > 0 && IsOpaque(left - 1, probeY))
            left--;
        while (right < width - 1 && IsOpaque(right + 1, probeY))
            right++;
        while (top > 0 && IsOpaque(centerX, top - 1))
            top--;
        while (bottom < height - 1 && IsOpaque(centerX, bottom + 1))
            bottom++;

        var area = new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        var hasFrame = left > 0 && right < width - 1 && bottom < height - 1;
        var isCentered = Math.Abs(left - (width - 1 - right)) <= EdgeTolerance && top <= EdgeTolerance;
        if (!hasFrame || !isCentered || Math.Abs(area.Width - area.Height) > EdgeTolerance || area.Width < width / 2)
            return image;

        var cover = new CroppedBitmap(image, area);
        cover.Freeze();
        return cover;
    }
}
