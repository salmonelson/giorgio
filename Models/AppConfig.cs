using System.Text.Json.Serialization;

namespace Giorgio.Models;

public sealed class AppConfig
{
    /// <summary>
    /// Podbijana w każdej wydanej wersji. Starsza konfiguracja nie jest przekształcana, tylko zastępowana
    /// layoutem pokazowym (<see cref="Services.DemoLayout"/>).
    /// </summary>
    public const int CurrentSchemaVersion = 8;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public bool IsLayoutUnlocked { get; set; }
    public DisconnectedMonitorBehavior DisconnectedMonitorBehavior { get; set; } = DisconnectedMonitorBehavior.Hide;
    public bool AutoSwitchProfiles { get; set; } = true;

    /// <summary>Paleta podpowiadana przy wyborze kolorów.</summary>
    public PaletteKind ColorPalette { get; set; } = PaletteKind.Standard;

    public Guid ActiveProfileId { get; set; }
    public List<LayoutProfile> Profiles { get; set; } = [];

    /// <summary>Skrót w menu Start był już raz utworzony.</summary>
    public bool HasStartMenuShortcut { get; set; }

    [JsonIgnore]
    public LayoutProfile ActiveProfile => Profiles.First(profile => profile.Id == ActiveProfileId);

    /// <summary>Widgety ze wszystkich profili.</summary>
    [JsonIgnore]
    public IEnumerable<WidgetDefinition> AllWidgets => Profiles.SelectMany(profile => profile.Widgets);

    public static AppConfig CreateDefault()
    {
        var profile = new LayoutProfile();
        return new AppConfig { Profiles = [profile], ActiveProfileId = profile.Id };
    }
}
