using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Odtwarzacz złożony z części, które można dowolnie ułożyć.</summary>
public partial class MediaPlayerView : UserControl
{
    /// <summary>Wysokość wiersza tekstu względem rozmiaru czcionki.</summary>
    private const double LineHeightRatio = 1.36;
    private const double GlyphRatio = 0.55;
    private const double PlainButtonRadius = 6;

    /// <summary>O ile podkład wystaje poza pasek postępu, względem mniejszego boku odtwarzacza.</summary>
    private const double ProgressPadding = 0.035;

    private const double MinGripHeight = 16;
    private const double MinKnobSize = 10;
    private const double KnobRatio = 1.8;

    private MediaPlayerContentViewModel? _viewModel;

    public MediaPlayerView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => Arrange();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Słabe powiązania: miniatury na mapie znikają bez jawnego odpinania, a widget żyje dłużej od nich.
        if (_viewModel is not null)
        {
            WeakEventManager<MediaPlayerContentViewModel, EventArgs>.RemoveHandler(
                _viewModel, nameof(MediaPlayerContentViewModel.StyleChanged), OnStyleChanged);
            PropertyChangedEventManager.RemoveHandler(_viewModel, OnProgressChanged, nameof(MediaPlayerContentViewModel.Progress));
        }

        _viewModel = e.NewValue as MediaPlayerContentViewModel;
        if (_viewModel is not null)
        {
            WeakEventManager<MediaPlayerContentViewModel, EventArgs>.AddHandler(
                _viewModel, nameof(MediaPlayerContentViewModel.StyleChanged), OnStyleChanged);
            PropertyChangedEventManager.AddHandler(_viewModel, OnProgressChanged, nameof(MediaPlayerContentViewModel.Progress));
        }

        Arrange();
    }

    private void OnStyleChanged(object? sender, EventArgs e) => Arrange();

    private void OnProgressChanged(object? sender, PropertyChangedEventArgs e) => UpdateProgress();

    private void UpdateProgress()
    {
        ProgressBar.Width = double.IsNaN(ProgressPart.Width) ? 0 : ProgressPart.Width * (_viewModel?.Progress ?? 0);
        // Ujemne marginesy pozwalają uchwytowi wystawać poza cienki pasek bez przycinania.
        var knob = ProgressKnob.Height;
        ProgressKnob.Margin = new Thickness(ProgressBar.Width - knob / 2, -knob, -knob, -knob);
    }

    private void OnProgressMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel is not { CanSeek: true })
            return;
        // Obsłużone tutaj, więc nie uruchomi akcji ani animacji kliknięcia całego widgeta.
        e.Handled = true;
        if (ProgressPart.CaptureMouse())
            DragTo(e);
    }

    private void OnProgressMouseMove(object sender, MouseEventArgs e)
    {
        if (ProgressPart.IsMouseCaptured)
            DragTo(e);
    }

    private async void OnProgressMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!ProgressPart.IsMouseCaptured || _viewModel is not { } viewModel)
            return;
        e.Handled = true;
        // Przed zwolnieniem myszy, bo utrata przechwycenia anuluje przeciąganie.
        var seek = viewModel.CommitProgressDragAsync();
        ProgressPart.ReleaseMouseCapture();
        await seek;
    }

    private void OnProgressCaptureLost(object sender, MouseEventArgs e) => _viewModel?.CancelProgressDrag();

    private void DragTo(MouseEventArgs e) =>
        _viewModel?.DragProgress(e.GetPosition(ProgressPart).X / Math.Max(1, ProgressPart.ActualWidth));

    private void Arrange()
    {
        if (_viewModel is null || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        foreach (FrameworkElement element in PartsLayer.Children)
            element.Visibility = Visibility.Collapsed;
        for (var i = 0; i < _viewModel.Parts.Count; i++)
        {
            var part = _viewModel.Parts[i];
            var element = GetElement(part.Kind);
            element.Visibility = part.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            Panel.SetZIndex(element, i);
            Place(element, part);
        }
    }

    private void Place(FrameworkElement element, MediaPart part)
    {
        var size = new Size(ActualWidth, ActualHeight);
        var rect = ElementLayout.ToRect(part.Frame, size);
        element.Width = rect.Width;
        element.Height = rect.Height;
        element.RenderTransform = new MatrixTransform(ElementLayout.GetMatrix(part.Frame, size));

        var brush = part.Color is { } color ? BrushParser.Parse(color, Colors.White) : FindColor(part.Kind switch
        {
            MediaPartKind.Title => ContentColor.Title,
            MediaPartKind.Artist => ContentColor.Artist,
            MediaPartKind.Progress => ContentColor.Progress,
            _ => ContentColor.Buttons
        });
        var radius = part.Rounding * Math.Min(rect.Width, rect.Height) / 2;
        switch (element)
        {
            case TextBlock text:
                text.FontSize = Math.Max(1, rect.Height / LineHeightRatio);
                text.Foreground = brush;
                text.TextAlignment = part.Alignment switch
                {
                    TextPlacement.Center => TextAlignment.Center,
                    TextPlacement.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                };
                break;
            case Button button:
                button.FontSize = Math.Max(1, Math.Min(rect.Width, rect.Height) * GlyphRatio);
                button.Foreground = brush;
                button.Background = _viewModel!.ButtonsBack;
                button.Tag = new CornerRadius(_viewModel.ButtonsBack is null ? PlainButtonRadius : Math.Min(rect.Width, rect.Height) / 2);
                break;
            case VolumeBar volume:
                volume.ApplyStyle(rect.Size, brush, FindColor(ContentColor.ProgressTrack), _viewModel!.ButtonsBack);
                break;
            case Border:
                ProgressBar.Fill = brush;
                var padding = Math.Min(size.Width, size.Height) * ProgressPadding;
                ProgressBackdrop.Fill = _viewModel!.ProgressBack;
                ProgressBackdrop.Margin = new Thickness(-padding);
                ProgressBackdrop.RadiusX = ProgressBackdrop.RadiusY = Math.Min(rect.Width, rect.Height) / 2 + padding;
                ProgressTrack.Fill = FindColor(ContentColor.ProgressTrack);
                ProgressTrack.RadiusX = ProgressTrack.RadiusY = ProgressBar.RadiusX = ProgressBar.RadiusY = radius;
                ProgressKnob.Width = ProgressKnob.Height = Math.Max(MinKnobSize, rect.Height * KnobRatio);
                ProgressGrip.Margin = new Thickness(0, Math.Min(0, (rect.Height - MinGripHeight) / 2), 0, Math.Min(0, (rect.Height - MinGripHeight) / 2));
                UpdateProgress();
                break;
            default:
                CoverBack.RadiusX = CoverBack.RadiusY = CoverImage.RadiusX = CoverImage.RadiusY = radius;
                break;
        }
    }

    private Brush FindColor(ContentColor part) => _viewModel!.PartColors.GetValueOrDefault(part) ?? _viewModel.Foreground;

    private FrameworkElement GetElement(MediaPartKind kind) => kind switch
    {
        MediaPartKind.Title => TitlePart,
        MediaPartKind.Artist => ArtistPart,
        MediaPartKind.Progress => ProgressPart,
        MediaPartKind.Previous => PreviousPart,
        MediaPartKind.PlayPause => PlayPausePart,
        MediaPartKind.Next => NextPart,
        MediaPartKind.SeekBack => SeekBackPart,
        MediaPartKind.SeekForward => SeekForwardPart,
        MediaPartKind.Volume => VolumePart,
        _ => CoverPart
    };
}
