using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Giorgio.Interop;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Zrzut całego pulpitu w pikselach fizycznych.</summary>
public sealed class ScreenCapture
{
    private readonly byte[] _pixels;

    private ScreenCapture(PixelRect bounds, byte[] pixels)
    {
        Bounds = bounds;
        _pixels = pixels;
    }

    public PixelRect Bounds { get; }

    /// <exception cref="Win32Exception">System odmówił dostępu do obrazu, np. na ekranie logowania.</exception>
    public static ScreenCapture Take(PixelRect bounds)
    {
        var screen = Gdi32.GetDC(IntPtr.Zero);
        try
        {
            return new ScreenCapture(bounds, Gdi32.Draw(bounds.Width, bounds.Height, memory =>
            {
                if (!Gdi32.BitBlt(memory, 0, 0, bounds.Width, bounds.Height,
                        screen, bounds.Left, bounds.Top, Gdi32.SrcCopy | Gdi32.CaptureBlt))
                    throw new Win32Exception();
            }));
        }
        finally
        {
            Gdi32.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Kolor piksela pulpitu; poza zrzutem najbliższego skrajnego.</summary>
    public Color GetColor(int x, int y)
    {
        x = Math.Clamp(x - Bounds.Left, 0, Bounds.Width - 1);
        y = Math.Clamp(y - Bounds.Top, 0, Bounds.Height - 1);
        var index = (y * Bounds.Width + x) * 4;
        return Color.FromRgb(_pixels[index + 2], _pixels[index + 1], _pixels[index]);
    }

    /// <summary>Fragment zrzutu; obszar poza pulpitem powtarza skrajne piksele.</summary>
    public BitmapSource Crop(PixelRect area)
    {
        var stride = area.Width * 4;
        var pixels = new byte[stride * area.Height];
        if (area.Left >= Bounds.Left && area.Right <= Bounds.Right && area.Top >= Bounds.Top && area.Bottom <= Bounds.Bottom)
        {
            for (var y = 0; y < area.Height; y++)
            {
                Buffer.BlockCopy(_pixels, ((area.Top - Bounds.Top + y) * Bounds.Width + area.Left - Bounds.Left) * 4,
                    pixels, y * stride, stride);
            }
        }
        else
        {
            for (var y = 0; y < area.Height; y++)
            {
                for (var x = 0; x < area.Width; x++)
                {
                    var color = GetColor(area.Left + x, area.Top + y);
                    var index = y * stride + x * 4;
                    (pixels[index], pixels[index + 1], pixels[index + 2]) = (color.B, color.G, color.R);
                }
            }
        }

        var bitmap = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }
}
