using System.Windows;
using Giorgio.Models;

namespace Giorgio.Views;

/// <summary>Pyta, czy dołączyć do pliku prywatne rzeczy, które są w layoucie.</summary>
public partial class ExportLayoutWindow : Window
{
    private ExportLayoutWindow(bool hasNotes, int slideCount, long slideBytes)
    {
        InitializeComponent();
        NotesBox.Visibility = hasNotes ? Visibility.Visible : Visibility.Collapsed;
        SlidesBox.Visibility = slideCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        SlidesBox.Content = $"Dołącz zdjęcia z pokazu slajdów ({slideCount}, {slideBytes / 1024.0 / 1024.0:0.#} MB)";
    }

    /// <returns>Null, gdy użytkownik zrezygnował.</returns>
    public static LayoutExportOptions? Ask(Window owner, bool hasNotes, int slideCount, long slideBytes)
    {
        if (!hasNotes && slideCount == 0)
            return new LayoutExportOptions(IncludesNotes: true, IncludesSlides: true);
        var window = new ExportLayoutWindow(hasNotes, slideCount, slideBytes) { Owner = owner };
        return window.ShowDialog() == true
            ? new LayoutExportOptions(window.NotesBox.IsChecked == true, window.SlidesBox.IsChecked == true) : null;
    }

    private void OnNextClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
