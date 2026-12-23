using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Giorgio.Interop;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.Views;

/// <summary>Nieruchomy obraz jednego ekranu z lupą przy kursorze.</summary>
public partial class ScreenColorPickerWindow : Window
{
    private const int ZoomRadiusPx = 6;
    private const double CursorDistance = 20;

    private readonly ScreenCapture _capture;
    private readonly PixelRect _monitor;
    private bool _isCompleted;

    public ScreenColorPickerWindow(ScreenCapture capture, PixelRect monitor)
    {
        InitializeComponent();
        _capture = capture;
        _monitor = monitor;
        Screen.Source = capture.Crop(monitor);
    }

    /// <summary>Wybrany kolor albo null po rezygnacji.</summary>
    public event EventHandler<Color?>? Completed;

    public event EventHandler? Moved;

    public void ShowOverlay()
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        WindowPositioner.SetRect(handle, _monitor);
        Show();
        // WPF przy pierwszym pokazaniu narzuca własny rozmiar.
        WindowPositioner.SetRect(handle, _monitor);
        UpdateMagnifier();
    }

    /// <summary>Pokazuje lupę tylko na ekranie, na którym jest kursor.</summary>
    public void UpdateMagnifier()
    {
        if (!User32.GetCursorPos(out var cursor)
            || cursor.X < _monitor.Left || cursor.X >= _monitor.Right || cursor.Y < _monitor.Top || cursor.Y >= _monitor.Bottom)
        {
            Magnifier.Visibility = Visibility.Collapsed;
            return;
        }

        var color = _capture.GetColor(cursor.X, cursor.Y);
        Sample.Background = new SolidColorBrush(color);
        ColorText.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        Zoomed.Source = _capture.Crop(new PixelRect(
            cursor.X - ZoomRadiusPx, cursor.Y - ZoomRadiusPx, 2 * ZoomRadiusPx + 1, 2 * ZoomRadiusPx + 1));
        Magnifier.Visibility = Visibility.Visible;
        Magnifier.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // Przy krawędzi ekranu lupa przeskakuje na drugą stronę kursora.
        var x = (cursor.X - _monitor.Left) * ActualWidth / _monitor.Width;
        var y = (cursor.Y - _monitor.Top) * ActualHeight / _monitor.Height;
        var size = Magnifier.DesiredSize;
        Canvas.SetLeft(Magnifier, x + CursorDistance + size.Width > ActualWidth ? x - CursorDistance - size.Width : x + CursorDistance);
        Canvas.SetTop(Magnifier, y + CursorDistance + size.Height > ActualHeight ? y - CursorDistance - size.Height : y + CursorDistance);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Moved?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (User32.GetCursorPos(out var cursor))
            Complete(_capture.GetColor(cursor.X, cursor.Y));
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Complete(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
            Complete(null);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        // Zamknięcie z zewnątrz (np. Alt+F4) też kończy wybieranie.
        Complete(null);
    }

    private void Complete(Color? color)
    {
        if (_isCompleted)
            return;
        _isCompleted = true;
        Completed?.Invoke(this, color);
    }
}
