using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Giorgio.Services;

/// <summary>Obrazka nie da się wczytać. Komunikat nadaje się do pokazania użytkownikowi.</summary>
public sealed class ImageLoadException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Wczytuje obrazki do pamięci bez blokowania plików. Można wywoływać z dowolnego wątku.</summary>
public sealed class ImageLoaderService
{
    private const string OrientationQuery = "System.Photo.Orientation";
    private const double MaxPixelSize = 16384;

    /// <param name="maxPixelSize">Limit dłuższego boku; większe zdjęcia są pomniejszane już przy dekodowaniu.</param>
    /// <exception cref="ImageLoadException">Plik nie istnieje, jest uszkodzony lub ma nieobsługiwany format.</exception>
    public BitmapImage Load(string path, int maxPixelSize = 2560) => Load(path, _ => maxPixelSize);

    /// <param name="area">Obszar w pikselach, który obrazek ma zakryć; większy jest pomniejszany już przy dekodowaniu.</param>
    /// <exception cref="ImageLoadException">Plik nie istnieje, jest uszkodzony lub ma nieobsługiwany format.</exception>
    public BitmapImage LoadCovering(string path, Size area) => Load(path, image =>
        Math.Max(image.Width, image.Height) * Math.Max(area.Width / image.Width, area.Height / image.Height));

    /// <param name="stream">Strumień z możliwością przewijania; pozostaje otwarty.</param>
    /// <exception cref="ImageLoadException">Dane są uszkodzone lub mają nieobsługiwany format.</exception>
    public BitmapImage Load(Stream stream, int maxPixelSize) => Load(stream, _ => maxPixelSize);

    private static BitmapImage Load(string path, Func<Size, double> getMaxPixelSize)
    {
        try
        {
            // Podgląd z Eksploratora lub trwające kopiowanie nie powinno przeszkadzać w odczycie.
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Load(stream, getMaxPixelSize);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ImageLoadException("Brak pliku obrazka.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ImageLoadException("Nie udało się wczytać obrazka.", ex);
        }
    }

    /// <param name="getMaxPixelSize">Limit dłuższego boku dla obrazka o podanym rozmiarze.</param>
    private static BitmapImage Load(Stream stream, Func<Size, double> getMaxPixelSize)
    {
        try
        {
            stream.Position = 0;
            var frame = BitmapDecoder.Create(
                stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            var (width, height) = (frame.PixelWidth, frame.PixelHeight);
            var rotation = ReadRotation(frame);
            var maxPixelSize = (int)Math.Ceiling(Math.Clamp(getMaxPixelSize(Rotate(width, height, rotation)), 1, MaxPixelSize));

            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = stream;
            image.Rotation = rotation;
            if (Math.Max(width, height) > maxPixelSize)
            {
                if (width >= height)
                    image.DecodePixelWidth = maxPixelSize;
                else
                    image.DecodePixelHeight = maxPixelSize;
            }

            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            // Kodeki WIC zgłaszają różne typy wyjątków, także COMException i OverflowException.
            throw new ImageLoadException("Nie udało się wczytać obrazka.", ex);
        }
    }

    /// <summary>Odczytuje rozmiar w pikselach, już po obrocie zapisanym w zdjęciu, bez dekodowania całości.</summary>
    /// <exception cref="ImageLoadException">Dane są uszkodzone lub mają nieobsługiwany format.</exception>
    public static Size ReadSize(Stream stream)
    {
        try
        {
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            return Rotate(frame.PixelWidth, frame.PixelHeight, ReadRotation(frame));
        }
        catch (Exception ex)
        {
            throw new ImageLoadException("Nie udało się wczytać obrazka.", ex);
        }
    }

    /// <summary>
    /// Czy obrazek ma przezroczyste miejsca. Sam format tego nie rozstrzyga: zrzuty ekranu mają kanał alfa,
    /// a są nieprzezroczyste.
    /// </summary>
    public static bool HasTransparency(BitmapSource image)
    {
        const byte almostOpaque = 250;
        const int rowsAtOnce = 64;
        if (image.Format == PixelFormats.Bgr24 || image.Format == PixelFormats.Bgr32)
            return false;

        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * rowsAtOnce];
        for (var y = 0; y < converted.PixelHeight; y += rowsAtOnce)
        {
            var rows = Math.Min(rowsAtOnce, converted.PixelHeight - y);
            converted.CopyPixels(new Int32Rect(0, y, converted.PixelWidth, rows), pixels, stride, 0);
            for (var i = 3; i < stride * rows; i += 4)
            {
                if (pixels[i] < almostOpaque)
                    return true;
            }
        }

        return false;
    }

    private static Size Rotate(int width, int height, Rotation rotation) =>
        rotation is Rotation.Rotate90 or Rotation.Rotate270 ? new Size(height, width) : new Size(width, height);

    /// <summary>Zdjęcia z telefonu są często zapisane bokiem, z właściwą orientacją tylko w EXIF.</summary>
    private static Rotation ReadRotation(BitmapFrame frame)
    {
        try
        {
            return (frame.Metadata as BitmapMetadata)?.GetQuery(OrientationQuery) switch
            {
                (ushort)3 => Rotation.Rotate180,
                (ushort)6 => Rotation.Rotate90,
                (ushort)8 => Rotation.Rotate270,
                _ => Rotation.Rotate0
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            // Format bez metadanych (np. BMP) albo uszkodzony EXIF nie przeszkadza w pokazaniu obrazka.
            return Rotation.Rotate0;
        }
    }
}
