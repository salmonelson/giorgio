using System.Text.Json.Serialization;

namespace Giorgio.Models;

/// <summary>Wydarzenie we wspólnym kalendarzu. Powtarzanie obejmuje tylko proste odstępy.</summary>
public sealed record CalendarEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public DateOnly Start { get; init; }

    /// <summary>Ostatni dzień wydarzenia, włącznie.</summary>
    public DateOnly End { get; init; }

    /// <summary>Null oznacza wydarzenie całodniowe.</summary>
    public TimeOnly? Time { get; init; }

    /// <summary>Godzina zakończenia w dniu <see cref="End"/>; null, gdy jej nie podano. Północ oznacza koniec tego dnia.</summary>
    public TimeOnly? EndTime { get; init; }

    public EventRepeat Repeat { get; init; } = EventRepeat.None;
    public int RepeatInterval { get; init; } = 1;

    /// <summary>Ostatni możliwy dzień rozpoczęcia powtórzenia; null = bez końca.</summary>
    public DateOnly? RepeatUntil { get; init; }
    public List<DateOnly> ExcludedDates { get; init; } = [];

    /// <summary>Odpowiednik w Kalendarzu Google; null, dopóki wydarzenie jest tylko na tym komputerze.</summary>
    public GoogleEventLink? Google { get; init; }

    /// <summary>Co zmieniono tutaj i jeszcze nie wysłano do Google.</summary>
    public CalendarFields UnsentFields { get; init; }

    /// <summary>Usunięte tutaj, ale jeszcze nie w Google. Takiego wydarzenia nie pokazujemy.</summary>
    public bool IsDeleted { get; init; }

    [JsonIgnore]
    public bool HasUnsentChanges => IsDeleted || UnsentFields != CalendarFields.None;
}

/// <param name="SeriesId">Wydarzenie powtarzane, którego to jest wystąpienie. Google podaje każde wystąpienie osobno.</param>
public sealed record GoogleEventLink(string CalendarId, string EventId, string? SeriesId, bool IsReadOnly);

[Flags]
public enum CalendarFields
{
    None = 0,
    Title = 1,
    Description = 2,

    /// <summary>Dni, godziny i powtarzanie.</summary>
    Schedule = 4,
    All = Title | Description | Schedule
}
