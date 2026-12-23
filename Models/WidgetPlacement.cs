namespace Giorgio.Models;

/// <summary>
/// Położenie widgeta względem monitora. Celowo bez współrzędnych wirtualnego pulpitu,
/// które tracą sens po zmianie układu ekranów.
/// </summary>
public sealed class WidgetPlacement
{
    public Guid WidgetId { get; set; }

    /// <summary>Docelowy monitor. Nie jest nadpisywany, gdy monitor jest tylko chwilowo odłączony.</summary>
    public string? MonitorId { get; set; }

    /// <summary>0 = główny, 1 = drugi itd. Używany, gdy <see cref="MonitorId"/> jest nieustalony.</summary>
    public int FallbackMonitorIndex { get; set; }

    /// <summary>Lewy górny róg widgeta (razem z obramowaniem) w poziomie, 0..1 szerokości WorkingArea.</summary>
    public double AnchorLeft { get; set; } = 0.4;

    /// <summary>Lewy górny róg widgeta (razem z obramowaniem) w pionie, 0..1 wysokości WorkingArea.</summary>
    public double AnchorTop { get; set; } = 0.3;

    /// <summary>Rozmiar samej treści, bez obramowania i cienia.</summary>
    public double WidthDip { get; set; } = 200;
    public double HeightDip { get; set; } = 200;

    /// <summary>Skaluje oba wymiary tym samym współczynnikiem, więc proporcje kształtu zostają zachowane.</summary>
    public bool ScaleWithMonitorHeight { get; set; }

    /// <summary>
    /// Wysokość WorkingArea (DIP), przy której ustalono rozmiar; punkt odniesienia
    /// dla <see cref="ScaleWithMonitorHeight"/>.
    /// </summary>
    public double? ReferenceWorkingAreaHeightDip { get; set; }

    public bool IsVisible { get; set; } = true;

    public WidgetPlacement Clone() => (WidgetPlacement)MemberwiseClone();
}
