namespace Giorgio.Models;

/// <summary>Treść i wygląd elementu z tekstem. Rozmiar pisma wynika z wysokości ramki elementu.</summary>
public sealed record TextConfig
{
    public string Value { get; set; } = "Tekst";
    public string FontFamily { get; set; } = "Segoe UI";

    /// <summary>Grubość czcionki, 1..999. Gdy czcionka takiej nie ma, używana jest najbliższa.</summary>
    public int FontWeight { get; set; } = 600;

    /// <summary>Kolor w formacie #AARRGGBB.</summary>
    public string Color { get; set; } = "#FFFFFFFF";
    public TextPlacement Alignment { get; set; } = TextPlacement.Center;

    /// <summary>Tekst może wychodzić poza kształt widgeta; w przeciwnym razie jest nim przycinany.</summary>
    public bool CanOverflow { get; set; }
}
