using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Giorgio.Controls;

/// <summary>Zamienia skoki kółka myszy na płynny, wyhamowujący ruch.</summary>
internal sealed class SmoothScroller
{
    private readonly ScrollViewer _viewer;
    private double _target;
    private bool _isScrolling;
    private TimeSpan _lastFrame;

    public SmoothScroller(ScrollViewer viewer)
    {
        _viewer = viewer;
        _viewer.PreviewMouseWheel += OnMouseWheel;
        _viewer.Unloaded += (_, _) => Stop();
        // Przeciągany pasek ma pierwszeństwo przed trwającym jeszcze ruchem od kółka.
        _viewer.AddHandler(ScrollBar.ScrollEvent, new ScrollEventHandler((_, _) => Stop()));
    }

    public void ScrollTo(double offset)
    {
        _target = Math.Clamp(offset, 0, _viewer.ScrollableHeight);
        if (_isScrolling)
            return;
        _isScrolling = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop()
    {
        if (!_isScrolling)
            return;
        _isScrolling = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        const double pixelsPerUnit = 0.5; // Ząbek kółka to 120 jednostek; touchpad wysyła mniejsze porcje.
        if (_viewer.ScrollableHeight <= 0.5)
            return;
        e.Handled = true;
        ScrollTo((_isScrolling ? _target : _viewer.VerticalOffset) - e.Delta * pixelsPerUnit);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        const double smoothingSeconds = 0.09;
        var now = ((RenderingEventArgs)e).RenderingTime;
        // WPF potrafi zgłosić tę samą klatkę dwa razy.
        if (now == _lastFrame)
            return;
        var elapsed = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : (now - _lastFrame).TotalSeconds;
        _lastFrame = now;

        // Zawartość mogła się w trakcie skrócić.
        _target = Math.Min(_target, _viewer.ScrollableHeight);
        var distance = _target - _viewer.VerticalOffset;
        if (Math.Abs(distance) < 0.4)
        {
            _viewer.ScrollToVerticalOffset(_target);
            Stop();
            return;
        }

        // Zwalnianie zależne od czasu, a nie liczby klatek, wygląda tak samo przy 60 i 165 Hz.
        _viewer.ScrollToVerticalOffset(_viewer.VerticalOffset + distance * (1 - Math.Exp(-elapsed / smoothingSeconds)));
    }
}
