using System.Text.Json;
using System.Text.Json.Serialization;

namespace Giorgio.Models;

/// <summary>Wygląd i działanie widgeta. Położenie przechowuje <see cref="WidgetPlacement"/> w profilu.</summary>
public sealed class WidgetDefinition
{
    public const string DefaultBackgroundColor = "#FF2B2F36";

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Nowy widget";
    public WidgetType Type { get; set; } = WidgetType.ImageShortcut;

    /// <summary>Rozmiar bazowy, używany przy pierwszym umieszczeniu widgeta.</summary>
    /// <remarks>Dotyczy samej treści; obramowanie i cień są dodawane na zewnątrz.</remarks>
    public double WidthDip { get; set; } = 200;
    public double HeightDip { get; set; } = 200;
    public bool LockAspectRatio { get; set; } = true;
    public double Opacity { get; set; } = 1.0;

    public HoverEffect HoverEffect { get; set; } = HoverEffect.None;

    public ShapeConfig Shape { get; set; } = new();

    /// <summary>Bez koloru tła pod elementami widać pulpit.</summary>
    public bool HasBackgroundColor { get; set; } = true;
    public string BackgroundColor { get; set; } = DefaultBackgroundColor;

    /// <summary>Zawartość widgeta, od spodu do wierzchu.</summary>
    public List<WidgetElement> Elements { get; set; } = [];

    public ImageEffect Effect { get; set; } = ImageEffect.None;

    /// <summary>Czy efekt obejmuje cały widget, czy tylko jego tło.</summary>
    public EffectScope EffectScope { get; set; } = EffectScope.Widget;

    /// <summary>Siła efektu, 0..1.</summary>
    public double EffectStrength { get; set; } = 0.4;

    public List<AnimationConfig> Animations { get; set; } = [];

    public ActionConfig Action { get; set; } = new();
    public ClockConfig Clock { get; set; } = new();

    public CutoutConfig Cutout { get; set; } = new();
    public MediaConfig Media { get; set; } = new();
    /// <summary>Pozycje listy w <see cref="WidgetType.NoteList"/>.</summary>
    public List<NoteItem> Notes { get; set; } = [];

    /// <summary>Kolor tekstu listy, kalendarza i odtwarzacza (zegar ma własny).</summary>
    public string TextColor { get; set; } = "#FFFFFFFF";

    /// <summary>Kolor wyróżnień: dzisiejszego dnia, licznika i paska postępu.</summary>
    public string AccentColor { get; set; } = "#FFF59E0B";

    /// <summary>
    /// Własne kolory części treści. Brak wpisu oznacza kolor wynikający z <see cref="TextColor"/>
    /// albo <see cref="AccentColor"/> (<see cref="Services.ContentColors"/>).
    /// </summary>
    public Dictionary<ContentColor, string> Colors { get; set; } = [];

    /// <summary>Czcionka listy i kalendarza (zegar i odtwarzacz mają własne).</summary>
    public string FontFamily { get; set; } = "Segoe UI";

    /// <summary>Typ, który oprócz obrazków ma własną treść.</summary>
    [JsonIgnore]
    public bool HasContent => Type is not (WidgetType.ImageShortcut or WidgetType.Cutout);

    /// <summary>Widget ma efekt na stałe albo pojawia się on w animacji.</summary>
    [JsonIgnore]
    public bool CanShowEffect => Effect != ImageEffect.None
        || Animations.Exists(animation => animation is { Kind: AnimationKind.WidgetEffect, Effect: not ImageEffect.None });

    [JsonIgnore]
    public IEnumerable<string> ImageFileNames =>
        Elements.Select(element => element.ImageFileName).Append(Cutout.ImageFileName).OfType<string>();

    /// <summary>
    /// Czy element należy do tła. Jeśli użytkownik o tym nie zdecydował, jest nim obrazek leżący na samym spodzie.
    /// </summary>
    public bool IsInBackground(WidgetElement element) =>
        element.Kind != ElementKind.Content &&
        (element.IsBackground ?? (element.Kind != ElementKind.Text && element == Elements.FirstOrDefault()));

    /// <summary>Dba o to, żeby treść widgeta miała dokładnie jedno miejsce wśród elementów.</summary>
    public void EnsureContentElement()
    {
        if (Type == WidgetType.Cutout)
            return;
        var first = Elements.Find(element => element.Kind == ElementKind.Content);
        Elements.RemoveAll(element => element.Kind == ElementKind.Content && (element != first || !HasContent));
        if (HasContent && first is null)
            Elements.Add(new WidgetElement { Kind = ElementKind.Content });
    }

    /// <summary>Niezależna kopia, razem z obiektami zagnieżdżonymi.</summary>
    public WidgetDefinition Clone() =>
        JsonSerializer.Deserialize<WidgetDefinition>(JsonSerializer.SerializeToUtf8Bytes(this))!;
}
