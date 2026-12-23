using Giorgio.Interop;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.Views;

/// <summary>Siatka na jednym ekranie: nad ikonami, pod widgetami. Nie reaguje na mysz.</summary>
internal sealed class GridWindow : LayeredWindow
{
    // Jasna linia z ciemnym cieniem jest widoczna i na jasnej, i na ciemnej tapecie.
    private const byte LineAlpha = 0x78;
    private const byte ShadowAlpha = 0x50;

    private (PixelRect Area, double Grid)? _drawn;

    public GridWindow() : base("Giorgio – siatka")
    {
        DesktopWindow.AddUnderlay(Handle);
        IsClickThrough = true;
    }

    /// <param name="area">Obszar roboczy ekranu w pikselach fizycznych.</param>
    /// <param name="grid">Odstęp linii w pikselach fizycznych.</param>
    public void Show(PixelRect area, double grid)
    {
        if (_drawn != (area, grid))
        {
            Draw(area, CreatePixels(area, grid), opacity: 1);
            _drawn = (area, grid);
        }

        ShowWithoutActivating();
    }

    public void Close()
    {
        DesktopWindow.RemoveUnderlay(Handle);
        Dispose();
    }

    private static byte[] CreatePixels(PixelRect area, double grid)
    {
        var pixels = new byte[area.Width * area.Height * 4];
        void SetPixel(int x, int y, bool isLine)
        {
            var index = (y * area.Width + x) * 4;
            if (!isLine && pixels[index + 3] != 0)
                return;
            // Biel pomnożona przez krycie; cień jest czarny.
            pixels[index] = pixels[index + 1] = pixels[index + 2] = isLine ? LineAlpha : (byte)0;
            pixels[index + 3] = isLine ? LineAlpha : ShadowAlpha;
        }

        var columns = SnapCalculator.GetLines(area.Width, grid);
        var rows = SnapCalculator.GetLines(area.Height, grid);
        foreach (var (offset, isLine) in new[] { (0, true), (1, false) })
        {
            foreach (var x in columns.Select(line => line + offset).Where(x => x < area.Width))
            {
                for (var y = 0; y < area.Height; y++)
                    SetPixel(x, y, isLine);
            }

            foreach (var y in rows.Select(line => line + offset).Where(y => y < area.Height))
            {
                for (var x = 0; x < area.Width; x++)
                    SetPixel(x, y, isLine);
            }
        }

        return pixels;
    }
}
