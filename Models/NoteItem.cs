namespace Giorgio.Models;

/// <summary>Pozycja listy do odhaczania.</summary>
public sealed class NoteItem
{
    public string Text { get; set; } = "";
    public bool IsDone { get; set; }
}
