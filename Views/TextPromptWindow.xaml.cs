using System.Windows;
using System.Windows.Controls;

namespace Giorgio.Views;

public partial class TextPromptWindow : Window
{
    private TextPromptWindow() => InitializeComponent();

    /// <returns>Wpisany niepusty tekst albo null, gdy użytkownik zrezygnował.</returns>
    public static string? Ask(Window owner, string title, string prompt, string initialText)
    {
        var window = new TextPromptWindow { Owner = owner, Title = title };
        window.PromptLabel.Content = prompt;
        window.InputBox.Text = initialText;
        window.InputBox.SelectAll();
        return window.ShowDialog() == true ? window.InputBox.Text.Trim() : null;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) =>
        OkButton.IsEnabled = !string.IsNullOrWhiteSpace(InputBox.Text);

    private void OnOkClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
