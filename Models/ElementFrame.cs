namespace Giorgio.Models;

/// <summary>
/// Miejsce elementu jako ułamki rozmiaru widgeta (a dla części odtwarzacza: rozmiaru odtwarzacza),
/// dzięki czemu układ zostaje zachowany po zmianie wielkości widgeta.
/// </summary>
/// <param name="X">Lewa krawędź przed obrotem.</param>
/// <param name="Y">Górna krawędź przed obrotem.</param>
/// <param name="Rotation">Obrót wokół środka elementu, w stopniach.</param>
public sealed record ElementFrame(double X, double Y, double Width, double Height, double Rotation = 0)
{
    public const double MinSize = 0.005;
    public const double MaxSize = 20;
    public const double MaxOffset = 20;

    /// <summary>Usuwa wartości, których nie da się narysować.</summary>
    public ElementFrame Normalize() => new(
        Clamp(X, -MaxOffset, MaxOffset, 0), Clamp(Y, -MaxOffset, MaxOffset, 0),
        Clamp(Width, MinSize, MaxSize, 1), Clamp(Height, MinSize, MaxSize, 1),
        double.IsFinite(Rotation) ? Math.IEEERemainder(Rotation, 360) : 0);

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
