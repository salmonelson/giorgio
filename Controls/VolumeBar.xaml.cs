using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Głośność w odtwarzaczu: przycisk wyciszenia i suwak. Reaguje też na kółko myszy.</summary>
public partial class VolumeBar : UserControl
{
    private const double WheelStep = 0.05;
    private const double GlyphRatio = 0.5;
    private const double IconRatio = 0.75;
    private const double TrackRatio = 0.12;
    private const double MinTrackHeight = 2;

    private static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        "Level", typeof(double), typeof(VolumeBar), new PropertyMetadata(0.0, (bar, _) => ((VolumeBar)bar).UpdateLevel()));

    public VolumeBar()
    {
        InitializeComponent();
        SetBinding(LevelProperty, new Binding(nameof(MediaPlayerContentViewModel.Volume)) { Mode = BindingMode.OneWay });
    }

    private MediaPlayerContentViewModel? ViewModel => DataContext as MediaPlayerContentViewModel;

    /// <param name="back">Podkład pod całością; null oznacza jego brak.</param>
    public void ApplyStyle(Size size, Brush color, Brush track, Brush? back)
    {
        var side = Math.Min(size.Width, size.Height);
        MuteButton.Width = side * IconRatio;
        MuteButton.FontSize = Math.Max(1, side * GlyphRatio);
        MuteButton.Foreground = Bar.Fill = color;
        Track.Fill = track;
        Track.Height = Bar.Height = Math.Max(MinTrackHeight, side * TrackRatio);
        Track.RadiusX = Track.RadiusY = Bar.RadiusX = Bar.RadiusY = Track.Height / 2;
        // Miejsce na uchwyt przy obu końcach suwaka.
        Slider.Margin = new Thickness(Knob.Width / 2, 0, Knob.Width / 2, 0);
        Backdrop.Fill = back;
        Backdrop.RadiusX = Backdrop.RadiusY = side / 2;
        Backdrop.Margin = new Thickness(0, 0, -side * TrackRatio, 0);
        UpdateLevel();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        ViewModel?.SetVolume((double)GetValue(LevelProperty) + WheelStep * e.Delta / Mouse.MouseWheelDeltaForOneLine);
    }

    private void UpdateLevel()
    {
        Bar.Width = Slider.ActualWidth * Math.Clamp((double)GetValue(LevelProperty), 0, 1);
        // Ujemne marginesy pozwalają uchwytowi wystawać poza suwak bez przycinania.
        Knob.Margin = new Thickness(Bar.Width - Knob.Width / 2, 0, -Knob.Width, 0);
    }

    private void OnSliderSizeChanged(object sender, SizeChangedEventArgs e) => UpdateLevel();

    private void OnSliderMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Obsłużone tutaj, więc nie uruchomi akcji ani animacji kliknięcia całego widgeta.
        e.Handled = true;
        if (Slider.CaptureMouse())
            DragTo(e);
    }

    private void OnSliderMouseMove(object sender, MouseEventArgs e)
    {
        if (Slider.IsMouseCaptured)
            DragTo(e);
    }

    private void OnSliderMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!Slider.IsMouseCaptured)
            return;
        e.Handled = true;
        Slider.ReleaseMouseCapture();
    }

    private void DragTo(MouseEventArgs e) => ViewModel?.SetVolume(e.GetPosition(Slider).X / Math.Max(1, Slider.ActualWidth));
}
