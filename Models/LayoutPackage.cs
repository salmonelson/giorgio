namespace Giorgio.Models;

/// <summary>Opis layoutu w pliku do przekazania innej osobie. Obrazki i kształty leżą w tym samym pliku obok niego.</summary>
public sealed class LayoutPackage
{
    /// <summary>Wersja konfiguracji (<see cref="AppConfig.CurrentSchemaVersion"/>), w której zapisano widgety.</summary>
    public int SchemaVersion { get; set; } = AppConfig.CurrentSchemaVersion;

    /// <summary>Layout bez identyfikatorów ekranów: położenia wskazują numer ekranu z <see cref="Screens"/>.</summary>
    public LayoutProfile Layout { get; set; } = new();

    /// <summary>Ekrany, na których ułożono widgety; u odbiorcy odpowiadają im kolejne ekrany, od głównego.</summary>
    public List<LayoutScreen> Screens { get; set; } = [];
}

/// <summary>Obszar roboczy ekranu w DIP; zera, gdy ekran był nieznany.</summary>
public sealed record LayoutScreen(double WidthDip, double HeightDip);

/// <param name="IncludesNotes">Dołącza pozycje list.</param>
/// <param name="IncludesSlides">Dołącza obrazki z folderów pokazów slajdów.</param>
public sealed record LayoutExportOptions(bool IncludesNotes, bool IncludesSlides);
