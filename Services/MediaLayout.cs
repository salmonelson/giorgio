using System.Windows;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Gotowe układy odtwarzacza: okładka obok opisu albo nad nim.</summary>
public static class MediaLayout
{
    private const double WideRatio = 1.6;
    private const double CoverRounding = 0.15;
    private static readonly Size WideSize = new(340, 110);
    private static readonly Size TallSize = new(220, 312);

    public static bool IsWide(Size size) => size.Width >= size.Height * WideRatio;

    /// <returns>Proporcje (szerokość / wysokość), dla których zaprojektowano układ.</returns>
    public static double GetAspectRatio(bool isWide)
    {
        var size = isWide ? WideSize : TallSize;
        return size.Width / size.Height;
    }

    /// <summary>Dodaje ukryte części, których nie było, gdy użytkownik układał odtwarzacz. Resztę układu zostawia bez zmian.</summary>
    public static void AddMissing(List<MediaPart> parts, Size size) =>
        parts.AddRange(Create(IsWide(size)).Where(part => !parts.Exists(existing => existing.Kind == part.Kind)).Select(part =>
        {
            part.IsVisible = false;
            return part;
        }).ToList());

    public static List<MediaPart> Create(bool isWide)
    {
        var size = isWide ? WideSize : TallSize;
        MediaPart Part(MediaPartKind kind, double x, double y, double width, double height, double rounding = 0) => new()
        {
            Kind = kind,
            Frame = ElementLayout.ToFrame(new Rect(x, y, width, height), size),
            Alignment = isWide ? TextPlacement.Left : TextPlacement.Center,
            Rounding = rounding
        };

        return isWide
            ?
            [
                Part(MediaPartKind.Cover, 0, 0, 110, 110, CoverRounding),
                Part(MediaPartKind.Title, 124, 9, 216, 26),
                Part(MediaPartKind.Artist, 124, 35, 216, 20),
                Part(MediaPartKind.Progress, 124, 63, 216, 4, 1),
                Part(MediaPartKind.Previous, 124, 74, 28, 30),
                Part(MediaPartKind.SeekBack, 152, 74, 28, 30),
                Part(MediaPartKind.PlayPause, 180, 74, 28, 30),
                Part(MediaPartKind.SeekForward, 208, 74, 28, 30),
                Part(MediaPartKind.Next, 236, 74, 28, 30),
                Part(MediaPartKind.Volume, 268, 74, 72, 30)
            ]
            :
            [
                Part(MediaPartKind.Cover, 20, 0, 180, 180, CoverRounding),
                Part(MediaPartKind.Title, 0, 188, 220, 26),
                Part(MediaPartKind.Artist, 0, 214, 220, 20),
                Part(MediaPartKind.Progress, 10, 242, 200, 4, 1),
                Part(MediaPartKind.Previous, 20, 250, 36, 34),
                Part(MediaPartKind.SeekBack, 56, 250, 36, 34),
                Part(MediaPartKind.PlayPause, 92, 250, 36, 34),
                Part(MediaPartKind.SeekForward, 128, 250, 36, 34),
                Part(MediaPartKind.Next, 164, 250, 36, 34),
                Part(MediaPartKind.Volume, 40, 286, 140, 26)
            ];
    }
}
