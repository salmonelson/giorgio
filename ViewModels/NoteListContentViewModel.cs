using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

public sealed partial class NoteItemViewModel(string text, bool isDone) : ObservableObject
{
    public string Text { get; } = text;

    [ObservableProperty]
    public partial bool IsDone { get; set; } = isDone;
}

/// <summary>Lista do odhaczania. Zmienia się ją wprost na widgecie.</summary>
public sealed partial class NoteListContentViewModel : ObservableObject, IDisposable
{
    private readonly List<NoteItemViewModel> _items;

    public NoteListContentViewModel(WidgetDefinition widget)
    {
        Title = widget.Name;
        _items = [.. widget.Notes.Select(note => new NoteItemViewModel(note.Text, note.IsDone))];
        Foreground = BrushParser.Parse(widget.TextColor, System.Windows.Media.Colors.White);
        Colors = ContentColors.CreateBrushes(widget);
        FontFamily = FontCatalog.Find(widget.FontFamily);
    }

    /// <summary>Użytkownik zmienił nazwę, pozycje albo ich stan.</summary>
    public event EventHandler? Edited;

    public string Title { get; private set; }

    /// <summary>Pozycje w kolejności dodania; widok może pokazywać je w innej.</summary>
    public IReadOnlyList<NoteItemViewModel> Items => _items;
    public bool IsEmpty => _items.Count == 0;
    public bool HasItems => !IsEmpty;
    public string Counter => $"{_items.Count(item => item.IsDone)}/{_items.Count}";

    public Brush Foreground { get; }
    public IReadOnlyDictionary<ContentColor, Brush> Colors { get; }
    public FontFamily FontFamily { get; }

    public List<NoteItem> CreateNotes() => [.. _items.Select(item => new NoteItem { Text = item.Text, IsDone = item.IsDone })];

    /// <returns>Dodana pozycja albo null, gdy tekst jest pusty.</returns>
    public NoteItemViewModel? Add(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        var item = new NoteItemViewModel(text, isDone: false);
        _items.Add(item);
        OnEdited();
        return item;
    }

    public void Rename(string title)
    {
        title = title.Trim();
        if (title.Length == 0 || title == Title)
            return;
        Title = title;
        OnEdited();
    }

    public void Dispose()
    {
        // Lista nie trzyma żadnych zasobów; interfejs jest wspólny dla wszystkich rodzajów treści.
    }

    [RelayCommand]
    private void Toggle(NoteItemViewModel item)
    {
        item.IsDone = !item.IsDone;
        OnEdited();
    }

    [RelayCommand]
    private void Remove(NoteItemViewModel item)
    {
        if (_items.Remove(item))
            OnEdited();
    }

    private void OnEdited()
    {
        OnPropertyChanged(string.Empty);
        Edited?.Invoke(this, EventArgs.Empty);
    }
}
