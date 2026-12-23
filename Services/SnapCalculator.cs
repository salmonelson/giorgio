using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Siatka ekranu: linie co stały odstęp od lewego górnego rogu obszaru roboczego.</summary>
public static class SnapCalculator
{
    /// <summary>Ustawia lewy górny róg prostokąta na najbliższym przecięciu linii, przy którym mieści się on w obszarze.</summary>
    /// <param name="grid">Odstęp siatki w pikselach fizycznych.</param>
    public static PixelRect Snap(PixelRect rect, PixelRect area, double grid) => rect with
    {
        Left = area.Left + SnapAxis(rect.Left - area.Left, area.Width - rect.Width, grid),
        Top = area.Top + SnapAxis(rect.Top - area.Top, area.Height - rect.Height, grid)
    };

    /// <summary>Odległości linii siatki od początku obszaru w pełnych pikselach, z pominięciem jego krawędzi.</summary>
    public static IEnumerable<int> GetLines(int length, double grid)
    {
        for (var i = 1; GetLine(i, grid) < length; i++)
            yield return GetLine(i, grid);
    }

    private static int SnapAxis(int start, int maxStart, double grid)
    {
        var index = Math.Max(0, (int)Math.Round(start / grid));
        while (index > 0 && GetLine(index, grid) > maxStart)
            index--;
        return GetLine(index, grid);
    }

    private static int GetLine(int index, double grid) => (int)Math.Round(index * grid);
}
