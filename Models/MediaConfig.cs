namespace Giorgio.Models;

public sealed class MediaConfig
{
    public string FontFamily { get; set; } = "Segoe UI";

    /// <summary>Dobiera kolor tła widgeta do okładki; bez niej zostaje zwykły kolor tła.</summary>
    public bool MatchesBackgroundToCover { get; set; }

    /// <summary>Kolor podkładu pod każdym przyciskiem; null oznacza brak podkładu.</summary>
    public string? ButtonsBackColor { get; set; }

    /// <summary>Kolor podkładu pod paskiem postępu; null oznacza brak podkładu.</summary>
    public string? ProgressBackColor { get; set; }

    /// <summary>Części odtwarzacza; pusta lista oznacza układ dobrany do proporcji.</summary>
    public List<MediaPart> Parts { get; set; } = [];
}

/// <summary>Część odtwarzacza; jej położenie jest liczone względem ramki odtwarzacza.</summary>
public sealed class MediaPart
{
    public MediaPartKind Kind { get; set; }
    public bool IsVisible { get; set; } = true;
    public ElementFrame Frame { get; set; } = new(0, 0, 1, 1);

    /// <summary>Własny kolor #AARRGGBB; null oznacza kolor tekstu albo wyróżnień widgeta.</summary>
    public string? Color { get; set; }
    public TextPlacement Alignment { get; set; } = TextPlacement.Left;

    /// <summary>Zaokrąglenie okładki i paska postępu: 0 = ostre rogi, 1 = koło lub pełne zaokrąglenie.</summary>
    public double Rounding { get; set; }
}
