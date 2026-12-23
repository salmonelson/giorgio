namespace Giorgio.Models;

/// <summary>Coś, co leży wewnątrz widgeta. Kolejność na liście widgeta to kolejność rysowania od spodu.</summary>
public sealed class WidgetElement
{
    public const double MinSlideSeconds = 1;
    public const double MaxSlideSeconds = 24 * 60 * 60;
    public const double MinTransitionSeconds = 0.1;
    public const double MaxTransitionSeconds = 10;

    public Guid Id { get; set; } = Guid.NewGuid();
    public ElementKind Kind { get; set; } = ElementKind.Image;

    /// <summary>
    /// Null oznacza ułożenie automatyczne: obrazek wypełnia cały kształt widgeta, a treść mieści się w środku.
    /// Takie ułożenie nadąża za zmianami kształtu.
    /// </summary>
    public ElementFrame? Frame { get; set; }
    public double Opacity { get; set; } = 1;
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }

    /// <summary>
    /// Czy element obejmuje efekt nałożony na samo tło. Null: decyduje <see cref="WidgetDefinition.IsInBackground"/>.
    /// </summary>
    public bool? IsBackground { get; set; }

    /// <summary>Nazwa pliku w katalogu assets\images (bez ścieżki); dotyczy <see cref="ElementKind.Image"/>.</summary>
    public string? ImageFileName { get; set; }

    /// <summary>Nazwa, pod którą użytkownik zna obrazek; plik w magazynie ma nazwę losową.</summary>
    public string? SourceName { get; set; }

    /// <summary>Ustawienia napisu; tylko dla <see cref="ElementKind.Text"/>.</summary>
    public TextConfig? Text { get; set; }

    // --- Pokaz slajdów ---

    public string? Folder { get; set; }

    /// <summary>Jak długo widać jeden obrazek.</summary>
    public double SlideSeconds { get; set; } = 10;
    public SlideTransition Transition { get; set; } = SlideTransition.Fade;
    public double TransitionSeconds { get; set; } = 1;
}
