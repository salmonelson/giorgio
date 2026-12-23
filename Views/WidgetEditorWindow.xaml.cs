using System.Runtime.InteropServices;
using System.Windows;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;
using Microsoft.Win32;

namespace Giorgio.Views;

public partial class WidgetEditorWindow : Window
{
    private readonly WidgetEditorViewModel _viewModel;

    public WidgetEditorWindow(WidgetEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += (_, _) => Close();
        Closed += (_, _) => viewModel.Dispose();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private async void OnUploadShapeClick(object sender, RoutedEventArgs e)
    {
        if (PickFile("Wybierz plik SVG", "Pliki SVG|*.svg") is { } path)
            ShowFileError(await _viewModel.UploadShapeAsync(path));
    }

    private async void OnAddImageClick(object sender, RoutedEventArgs e)
    {
        if (PickImage() is { } path)
            ShowFileError(await _viewModel.AddImageAsync(path));
    }

    private async void OnUploadCutoutClick(object sender, RoutedEventArgs e)
    {
        if (PickImage() is { } path)
            ShowFileError(await _viewModel.UploadCutoutAsync(path));
    }

    private void OnAddSlideshowClick(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Wybierz folder z obrazkami") is { } folder)
            _viewModel.Elements.AddSlideshow(folder);
    }

    private void OnBrowseSlideshowClick(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Wybierz folder z obrazkami") is { } folder)
            _viewModel.Elements.Folder = folder;
    }

    private void OnBrowseTargetClick(object sender, RoutedEventArgs e)
    {
        var target = _viewModel.ActionKind == ClickActionKind.OpenFolder
            ? PickFolder("Wybierz folder")
            : PickFile("Wybierz plik lub program", "Wszystkie pliki|*.*");
        if (target is not null)
            _viewModel.ActionTarget = target;
    }

    private void OnPasteSpotifyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
                _viewModel.ActionTarget = Clipboard.GetText().Trim();
        }
        catch (COMException)
        {
            // Schowek bywa chwilowo zajęty przez inny program; wystarczy kliknąć ponownie.
        }
    }

    private void ShowFileError(string? message)
    {
        if (message is not null)
            MessageBox.Show(this, message, "Giorgio", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private string? PickImage()
    {
        var patterns = string.Join(';', AssetStorageService.SupportedImageExtensions.Select(extension => "*" + extension));
        return PickFile("Wybierz obrazek", $"Obrazki|{patterns}");
    }

    private string? PickFile(string title, string filter)
    {
        // Skróty (.lnk) zostawiamy bez rozwijania, żeby zachować ich argumenty.
        var dialog = new OpenFileDialog { Title = title, Filter = filter, DereferenceLinks = false };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }
}
