using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Giorgio.Models;

namespace Giorgio.Controls;

/// <summary>Dowolny kolor: pole nasycenia i jasności, suwak odcienia i suwak krycia.</summary>
public partial class ColorPicker : UserControl
{
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor), typeof(Color), typeof(ColorPicker), new FrameworkPropertyMetadata(
            Colors.White, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (picker, e) => ((ColorPicker)picker).OnSelectedColorChanged((Color)e.NewValue)));

    /// <summary>Trzymane osobno: z szarości i czerni nie da się odtworzyć wybranego odcienia.</summary>
    private HsvColor _hsv = HsvColor.FromColor(Colors.White);
    private bool _isUpdating;

    public ColorPicker()
    {
        InitializeComponent();
        ShadeArea.MouseLeftButtonDown += OnShadeMouseDown;
        ShadeArea.MouseMove += OnShadeMouseMove;
        ShadeArea.MouseLeftButtonUp += (_, _) => ShadeArea.ReleaseMouseCapture();
        ShadeArea.SizeChanged += (_, _) => UpdateControls();
        UpdateControls();
    }

    public Color SelectedColor
    {
        get => (Color)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    private void OnShadeMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ShadeArea.CaptureMouse())
            PickShade(e.GetPosition(ShadeArea));
        e.Handled = true;
    }

    private void OnShadeMouseMove(object sender, MouseEventArgs e)
    {
        if (ShadeArea.IsMouseCaptured)
            PickShade(e.GetPosition(ShadeArea));
    }

    private void PickShade(Point position) => Pick(_hsv with
    {
        Saturation = Math.Clamp(position.X / ShadeArea.ActualWidth, 0, 1),
        Value = 1 - Math.Clamp(position.Y / ShadeArea.ActualHeight, 0, 1)
    });

    private void OnHueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUpdating)
            Pick(_hsv with { Hue = e.NewValue });
    }

    private void OnAlphaChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isUpdating)
            Pick(_hsv);
    }

    private void Pick(HsvColor color)
    {
        _hsv = color;
        _isUpdating = true;
        SetCurrentValue(SelectedColorProperty, color.ToColor((byte)Math.Round(AlphaSlider.Value * 2.55)));
        _isUpdating = false;
        UpdateControls();
    }

    private void OnSelectedColorChanged(Color color)
    {
        if (_isUpdating)
            return;

        var hsv = HsvColor.FromColor(color);
        _hsv = hsv.Saturation == 0 || hsv.Value == 0 ? hsv with { Hue = _hsv.Hue } : hsv;
        UpdateControls();
    }

    private void UpdateControls()
    {
        _isUpdating = true;
        HueSlider.Value = _hsv.Hue;
        AlphaSlider.Value = SelectedColor.A / 2.55;
        _isUpdating = false;
        HueFill.Fill = new SolidColorBrush(new HsvColor(_hsv.Hue, 1, 1).ToColor());
        Canvas.SetLeft(ShadeMarker, _hsv.Saturation * ShadeArea.ActualWidth - ShadeMarker.Width / 2);
        Canvas.SetTop(ShadeMarker, (1 - _hsv.Value) * ShadeArea.ActualHeight - ShadeMarker.Height / 2);
    }
}
