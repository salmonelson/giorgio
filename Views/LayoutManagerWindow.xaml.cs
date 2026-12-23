using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Giorgio.Services;
using Giorgio.ViewModels;
using Microsoft.Win32;

namespace Giorgio.Views;

public partial class LayoutManagerWindow : Window
{
    private const string LayoutFilter = $"Layout Giorgio|*{LayoutPackageService.Extension}";

    private readonly LayoutManagerViewModel _viewModel;

    public LayoutManagerWindow(LayoutManagerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        viewModel.Confirm = message => MessageBox.Show(
            this, message, "Giorgio", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        viewModel.ShowError = message =>
            MessageBox.Show(this, message, "Giorgio", MessageBoxButton.OK, MessageBoxImage.Warning);
        DataContext = viewModel;
        Activated += (_, _) => viewModel.RefreshWallpapers();
        Closed += (_, _) => viewModel.Dispose();
    }

    private void OnNewProfileClick(object sender, RoutedEventArgs e)
    {
        if (NewProfileWindow.Ask(this, _viewModel.Profiles) is { } answer)
            _viewModel.CreateProfile(answer.Name, answer.SourceProfileId);
    }

    private void OnRenameProfileClick(object sender, RoutedEventArgs e)
    {
        if (TextPromptWindow.Ask(this, "Zmień nazwę", "Nowa nazwa profilu:", _viewModel.ActiveProfileName) is { } name)
            _viewModel.RenameProfile(name);
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        var (slideCount, slideBytes) = await _viewModel.MeasureSlidesAsync();
        if (!IsLoaded || ExportLayoutWindow.Ask(this, _viewModel.HasNotes, slideCount, slideBytes) is not { } options)
            return;
        var dialog = new SaveFileDialog
        {
            Title = "Eksportuj layout", Filter = LayoutFilter, DefaultExt = LayoutPackageService.Extension,
            FileName = string.Concat(_viewModel.ActiveProfileName.Split(Path.GetInvalidFileNameChars()))
        };
        if (dialog.ShowDialog(this) == true)
            await _viewModel.ExportLayoutAsync(dialog.FileName, options);
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Importuj layout", Filter = LayoutFilter };
        if (dialog.ShowDialog(this) == true)
            await _viewModel.ImportLayoutAsync(dialog.FileName);
    }

    private void OnWidgetDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Podwójne kliknięcie pustego miejsca lub paska przewijania nie dotyczy żadnego widgeta.
        if (ItemsControl.ContainerFromElement((ListBox)sender, (DependencyObject)e.OriginalSource) is ListBoxItem)
            _viewModel.EditSelectedCommand.Execute(null);
    }
}
