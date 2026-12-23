namespace Giorgio.Models;

public sealed class ActionConfig
{
    public ClickActionKind Kind { get; set; } = ClickActionKind.None;

    /// <summary>Ścieżka, adres albo link ze Spotify, zależnie od <see cref="Kind"/>.</summary>
    public string? Target { get; set; }
    public ClickTrigger Trigger { get; set; } = ClickTrigger.SingleClick;
}
