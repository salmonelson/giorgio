using System.Text.Json.Serialization;

namespace Giorgio.Models;

/// <summary>
/// Tempo zmiany jako krzywa Béziera od (0, 0) do (1, 1), z dwoma uchwytami jak w CSS cubic-bezier.
/// X to upływ czasu, Y to stopień zmiany; Y poza zakresem 0..1 daje cofnięcie na początku albo przeskok na końcu.
/// </summary>
public sealed record EasingCurve(double X1, double Y1, double X2, double Y2)
{
    public const double MinY = -0.5;
    public const double MaxY = 1.5;

    public static EasingCurve Linear { get; } = new(0.25, 0.25, 0.75, 0.75);
    public static EasingCurve Smooth { get; } = new(0.45, 0, 0.55, 1);
    public static EasingCurve SlowStart { get; } = new(0.55, 0, 0.9, 0.6);
    public static EasingCurve SlowEnd { get; } = new(0.1, 0.4, 0.45, 1);
    public static EasingCurve Overshoot { get; } = new(0.3, 0.9, 0.5, 1.45);

    [JsonIgnore]
    public bool IsValid => double.IsFinite(X1) && double.IsFinite(Y1) && double.IsFinite(X2) && double.IsFinite(Y2);

    /// <summary>Uchwyty w zakresie, w którym czas zawsze płynie do przodu.</summary>
    public EasingCurve Limit() => new(
        Math.Clamp(X1, 0, 1), Math.Clamp(Y1, MinY, MaxY), Math.Clamp(X2, 0, 1), Math.Clamp(Y2, MinY, MaxY));

    /// <param name="time">Część czasu, która upłynęła, 0..1.</param>
    /// <returns>Stopień zmiany; na końcach dokładnie 0 i 1.</returns>
    public double Evaluate(double time)
    {
        if (time <= 0)
            return 0;
        if (time >= 1)
            return 1;

        // X rośnie na całej krzywej, więc połowienie zawsze trafia; 30 kroków to dokładność lepsza niż piksel.
        double low = 0, high = 1;
        for (var i = 0; i < 30; i++)
        {
            var middle = (low + high) / 2;
            if (GetCoordinate(X1, X2, middle) < time)
                low = middle;
            else
                high = middle;
        }

        return GetCoordinate(Y1, Y2, (low + high) / 2);
    }

    private static double GetCoordinate(double first, double second, double t) =>
        3 * (1 - t) * (1 - t) * t * first + 3 * (1 - t) * t * t * second + t * t * t;
}
