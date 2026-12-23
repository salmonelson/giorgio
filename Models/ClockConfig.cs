namespace Giorgio.Models;

public sealed class ClockConfig
{
    public ClockStyle Style { get; set; } = ClockStyle.Digital;

    /// <summary>Format daty i godziny .NET, np. „HH:mm” lub „HH:mm:ss”.</summary>
    public string Format { get; set; } = "HH:mm";

    /// <summary>Kolor cyfr albo wskazówek i tarczy, w formacie #AARRGGBB.</summary>
    public string Color { get; set; } = "#FFFFFFFF";
    public string FontFamily { get; set; } = "Segoe UI";

    /// <summary>Grubość czcionki, 1..999. Gdy czcionka takiej nie ma, używana jest najbliższa.</summary>
    public int FontWeight { get; set; } = 600;

    // --- Zegar ze wskazówkami ---

    public DialMarks DialMarks { get; set; } = DialMarks.Ticks;
    /// <summary>Kolor oznaczeń na tarczy; null oznacza <see cref="Color"/>.</summary>
    public string? MarksColor { get; set; }
    public bool HasSecondHand { get; set; } = true;
    public string SecondHandColor { get; set; } = "#FFF59E0B";
}
