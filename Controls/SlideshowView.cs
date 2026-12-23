using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Giorgio.Models;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Wypełnia swoją ramkę bieżącym obrazkiem pokazu i animuje przejście do następnego.</summary>
public sealed class SlideshowView : Grid
{
    /// <summary>Okno widgeta jest przezroczyste, więc każda klatka kosztuje; tyle wystarcza do płynnego ruchu.</summary>
    private const int FramesPerSecond = 30;

    private static readonly SlideTransition[] Transitions =
        [SlideTransition.Fade, SlideTransition.Push, SlideTransition.Cover, SlideTransition.Wipe, SlideTransition.Zoom];

    /// <summary>Postęp przejścia, 0..1.</summary>
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(SlideshowView), new PropertyMetadata(1.0, (view, _) => ((SlideshowView)view).ShowProgress()));

    private readonly Rectangle _previous = new();
    private readonly Rectangle _current = new();
    private readonly TextBlock _message = new()
    {
        Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12)
    };

    private SlideshowContentViewModel? _viewModel;
    private SlideTransition _transition;
    private bool _isPreviousFading;
    private bool _isViewing;

    public SlideshowView()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Children.Add(_previous);
        Children.Add(_current);
        Children.Add(_message);
        Finish();
        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += (_, _) => UpdateViewing();
    }

    /// <summary>Trwa przejście między obrazkami.</summary>
    public bool IsChanging => _previous.Fill is not null;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        StopViewing();
        // Słabe powiązanie: miniatury na mapie znikają bez jawnego odpinania, a pokaz żyje dłużej od nich.
        if (_viewModel is not null)
            PropertyChangedEventManager.RemoveHandler(_viewModel, OnViewModelChanged, string.Empty);
        _viewModel = e.NewValue as SlideshowContentViewModel;
        if (_viewModel is not null)
            PropertyChangedEventManager.AddHandler(_viewModel, OnViewModelChanged, string.Empty);
        Show(_viewModel?.Current, isAnimated: false);
        _message.Text = _viewModel?.Message;
        UpdateViewing();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SlideshowContentViewModel.Current))
            Show(_viewModel?.Current, isAnimated: IsVisible && _viewModel?.IsNewSlide == true);
        else
            _message.Text = _viewModel?.Message;
    }

    private void UpdateViewing()
    {
        if (!IsVisible)
        {
            StopViewing();
        }
        else if (!_isViewing && _viewModel is not null)
        {
            _isViewing = true;
            _viewModel.AddViewer();
        }
    }

    private void StopViewing()
    {
        if (!_isViewing)
            return;
        _isViewing = false;
        _viewModel?.RemoveViewer();
    }

    private void Show(BitmapImage? image, bool isAnimated)
    {
        // Przerwane przejście kończymy od razu, żeby nowe zaczęło się od całego obrazka.
        BeginAnimation(ProgressProperty, null);
        Finish();
        var previous = _current.Fill;
        _current.Fill = image is null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        if (!isAnimated || previous is null || image is null
            || _viewModel is not { Transition: not SlideTransition.None, TransitionDuration: var duration } viewModel)
            return;

        _transition = viewModel.Transition == SlideTransition.Random ? PickTransition() : viewModel.Transition;
        _previous.Fill = previous;
        // Spod obrazka z przezroczystym tłem poprzedni zniknąłby nagle dopiero na końcu.
        _isPreviousFading = viewModel.IsTransparent && _transition != SlideTransition.Push;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.LowQuality);
        var animation = new DoubleAnimation(0, 1, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, FramesPerSecond);
        animation.Completed += (_, _) =>
        {
            // Zdarzenie zastąpionej animacji nie może przerwać następnej.
            if (ReferenceEquals(_previous.Fill, previous))
                Finish();
        };
        BeginAnimation(ProgressProperty, animation);
        ShowProgress();
    }

    private void Finish()
    {
        _previous.Fill = null;
        foreach (var layer in (Rectangle[])[_previous, _current])
        {
            layer.Opacity = 1;
            layer.Clip = null;
            layer.RenderTransform = Transform.Identity;
            layer.RenderTransformOrigin = new Point(0.5, 0.5);
        }

        // Dokładne skalowanie jest zbyt wolne w ruchu, a przy nieruchomym obrazku wykonuje się tylko raz.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    private void ShowProgress()
    {
        if (!IsChanging)
            return;
        var progress = (double)GetValue(ProgressProperty);
        if (_isPreviousFading)
            _previous.Opacity = Math.Min(1, (1 - progress) * 3);
        switch (_transition)
        {
            case SlideTransition.Fade:
                _current.Opacity = progress;
                break;
            case SlideTransition.Push:
                _current.RenderTransform = new TranslateTransform((1 - progress) * ActualWidth, 0);
                _previous.RenderTransform = new TranslateTransform(-progress * ActualWidth, 0);
                break;
            case SlideTransition.Cover:
                _current.RenderTransform = new TranslateTransform((1 - progress) * ActualWidth, 0);
                break;
            case SlideTransition.Wipe:
                _current.Clip = new RectangleGeometry(new Rect(0, 0, progress * ActualWidth, ActualHeight));
                break;
            case SlideTransition.Zoom:
                _current.Opacity = progress;
                _current.RenderTransform = new ScaleTransform(0.8 + 0.2 * progress, 0.8 + 0.2 * progress);
                _previous.RenderTransform = new ScaleTransform(1 + 0.4 * progress, 1 + 0.4 * progress);
                break;
        }
    }

    /// <summary>Losuje przejście inne niż ostatnie.</summary>
    private SlideTransition PickTransition()
    {
        var candidates = Transitions.Where(transition => transition != _transition).ToList();
        return candidates[Random.Shared.Next(candidates.Count)];
    }
}
