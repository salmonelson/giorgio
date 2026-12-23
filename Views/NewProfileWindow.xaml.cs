using System.Windows;
using System.Windows.Controls;
using Giorgio.ViewModels;

namespace Giorgio.Views;

/// <param name="SourceProfileId">Profil do skopiowania; null oznacza pusty.</param>
public sealed record NewProfileAnswer(string Name, Guid? SourceProfileId);

public partial class NewProfileWindow : Window
{
    private NewProfileWindow(IEnumerable<Option<Guid>> profiles)
    {
        InitializeComponent();
        SourceBox.ItemsSource = profiles
            .Select(profile => new Option<Guid?>(profile.Value, $"Kopia profilu „{profile.Label}”"))
            .Prepend(new Option<Guid?>(null, "Pusty profil"))
            .ToList();
        SourceBox.SelectedIndex = 0;
        NameBox.SelectAll();
    }

    /// <returns>Null, gdy użytkownik zrezygnował.</returns>
    public static NewProfileAnswer? Ask(Window owner, IEnumerable<Option<Guid>> profiles)
    {
        var window = new NewProfileWindow(profiles) { Owner = owner };
        return window.ShowDialog() == true
            ? new NewProfileAnswer(window.NameBox.Text.Trim(), (window.SourceBox.SelectedItem as Option<Guid?>)?.Value)
            : null;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        // Zdarzenie przychodzi też w trakcie tworzenia okna, zanim powstanie przycisk.
        if (CreateButton is not null)
            CreateButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
    }

    private void OnCreateClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
