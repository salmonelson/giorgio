using System.Windows.Media;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Część treści widgeta, która może mieć własny kolor.</summary>
/// <param name="GetDefault">Kolor używany, dopóki użytkownik nie wybierze własnego.</param>
public sealed record ContentColorRole(
    ContentColor Part,
    string Label,
    Func<WidgetDefinition, string?> Get,
    Action<WidgetDefinition, string?> Set,
    Func<WidgetDefinition, string> GetDefault)
{
    public string Find(WidgetDefinition widget) => Get(widget) ?? GetDefault(widget);
}

/// <summary>Kolory poszczególnych części zegara, odtwarzacza, listy i kalendarza.</summary>
public static class ContentColors
{
    /// <summary>Czytelny na jasnych wyróżnieniach, takich jak domyślne.</summary>
    private const string DarkText = "#FF111827";

    private static readonly IReadOnlyList<ContentColorRole> CalendarRoles =
    [
        Create(ContentColor.Header, "Miesiąc i strzałki", GetText),
        Create(ContentColor.DayNames, "Nazwy dni", widget => Fade(widget.TextColor, 0.7)),
        Create(ContentColor.Weekend, "Soboty i niedziele", GetText),
        Create(ContentColor.TodayMark, "Dzisiejszy dzień", GetAccent),
        Create(ContentColor.TodayNumber, "Dzisiejszy dzień: cyfry", _ => DarkText),
        Create(ContentColor.Events, "Wydarzenia", GetAccent)
    ];

    private static readonly IReadOnlyList<ContentColorRole> NoteListRoles =
    [
        Create(ContentColor.Header, "Nagłówek", GetText),
        Create(ContentColor.Bullets, "Punktory", GetText),
        Create(ContentColor.CounterMark, "Licznik", GetAccent),
        Create(ContentColor.CounterNumber, "Licznik: cyfry", _ => DarkText)
    ];

    private static readonly IReadOnlyList<ContentColorRole> MediaRoles =
    [
        Create(ContentColor.Title, "Tytuł", GetText),
        Create(ContentColor.Artist, "Wykonawca", widget => Fade(widget.TextColor, 0.8)),
        Create(ContentColor.Progress, "Pasek postępu", GetAccent),
        Create(ContentColor.ProgressTrack, "Tło paska", widget => Fade(widget.TextColor, 0.25)),
        Create(ContentColor.Buttons, "Przyciski", GetText)
    ];

    private static readonly IReadOnlyList<ContentColorRole> AnalogClockRoles =
    [
        new(ContentColor.DialMarks, "Kolor oznaczeń", widget => widget.Clock.MarksColor, (widget, color) => widget.Clock.MarksColor = color, widget => widget.Clock.Color)
    ];

    /// <summary>Części, które można pokolorować w tym widgecie, poza kolorem tekstu i wyróżnień.</summary>
    public static IReadOnlyList<ContentColorRole> GetRoles(WidgetDefinition widget) => widget.Type switch
    {
        WidgetType.Calendar => CalendarRoles,
        WidgetType.NoteList => NoteListRoles,
        WidgetType.MediaPlayer => MediaRoles,
        WidgetType.ClockImage when widget.Clock is { Style: ClockStyle.Analog, DialMarks: not DialMarks.None } => AnalogClockRoles,
        _ => []
    };

    /// <summary>Pędzle dla wszystkich części treści tego widgeta.</summary>
    public static IReadOnlyDictionary<ContentColor, Brush> CreateBrushes(WidgetDefinition widget) =>
        GetRoles(widget).ToDictionary(role => role.Part, role => (Brush)BrushParser.Parse(role.Find(widget), Colors.White));

    private static ContentColorRole Create(ContentColor part, string label, Func<WidgetDefinition, string> getDefault) => new(
        part, label, widget => widget.Colors.GetValueOrDefault(part),
        (widget, color) =>
        {
            if (color is null)
                widget.Colors.Remove(part);
            else
                widget.Colors[part] = color;
        },
        getDefault);

    private static string GetText(WidgetDefinition widget) => widget.TextColor;

    private static string GetAccent(WidgetDefinition widget) => widget.AccentColor;

    private static string Fade(string color, double opacity)
    {
        var result = BrushParser.TryParse(color) ?? Colors.White;
        result.A = (byte)Math.Round(result.A * opacity);
        return result.ToString();
    }
}
