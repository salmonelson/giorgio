using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Kolor jednej części treści w edytorze. Dopóki nie jest własny, podąża za kolorem tekstu lub wyróżnień.</summary>
/// <param name="edit">Zapisuje w kopii roboczej podany kolor; null przywraca domyślny.</param>
public sealed partial class ContentColorViewModel(
    ContentColorRole role, WidgetDefinition draft, Action<ContentColorRole, string?> edit) : ObservableObject
{
    public string Label => role.Label;

    public string Color
    {
        get => role.Find(draft);
        set
        {
            if (value == Color)
                return;
            edit(role, value);
            Refresh();
        }
    }

    public bool IsOwn => role.Get(draft) is not null;
    public bool IsValid => BrushParser.IsValid(Color);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Color));
        OnPropertyChanged(nameof(IsOwn));
    }

    [RelayCommand]
    private void Reset()
    {
        edit(role, null);
        Refresh();
    }
}
