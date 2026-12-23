using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Giorgio.Interop;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;

namespace Giorgio.Views;

/// <summary>
/// Samodzielny obrazek o dowolnym obrysie. Nie korzysta z okna WPF: gotowy obraz jest przekazywany systemowi raz,
/// a potem nie wymaga żadnej pracy. Przez przezroczyste miejsca zawsze można kliknąć ikony, a bez przypisanej
/// akcji kliknięcia przechodzą przez cały obrazek.
/// </summary>
internal sealed class CutoutWindow : LayeredWindow, IWidgetWindow
{
    private const double MovingOpacity = 0.55;

    /// <summary>Niemal niewidoczne resztki po wycinaniu tła nie mogą łapać kliknięć.</summary>
    private const byte MinAlpha = 10;

    private readonly WidgetViewModel _viewModel;
    private readonly WidgetServices _services;
    private readonly Func<bool> _isLayoutUnlocked;
    private readonly WidgetMover _mover;
    private PixelRect _rect;
    private Picture? _drawn;
    private Picture? _requested;
    private int _pressedClickCount;
    private bool _isWanted;

    public CutoutWindow(WidgetViewModel viewModel, WidgetServices services, Func<bool> isLayoutUnlocked)
        : base("Giorgio")
    {
        _viewModel = viewModel;
        _services = services;
        _isLayoutUnlocked = isLayoutUnlocked;
        _mover = new WidgetMover(Handle, isLayoutUnlocked, IsCursorOver);
        _mover.Moving += (_, move) => Moving?.Invoke(this, move);
        _mover.Cancelled += (_, e) => MoveCancelled?.Invoke(this, e);
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    public event EventHandler<ClickTrigger>? Clicked;
    public event EventHandler<WidgetMove>? Moving;
    public event EventHandler? MoveCancelled;
    public event EventHandler? DpiMessageReceived;

    public bool IsBeingMoved => _mover.IsMoving;

    private double Opacity => _viewModel.Definition.Opacity * (_viewModel.IsBeingMoved ? MovingOpacity : 1);

    public void ShowAt(PixelRect rect)
    {
        _isWanted = true;
        _rect = rect;
        UpdateClickThrough();
        _ = UpdatePictureAsync();
    }

    public new void Hide()
    {
        _isWanted = false;
        _mover.StopNudging();
        base.Hide();
    }

    public void Close()
    {
        _isWanted = false;
        _mover.StopNudging();
        _viewModel.PropertyChanged -= OnViewModelChanged;
        Dispose();
    }

    protected override bool HandleMessage(uint message, IntPtr wParam, IntPtr lParam)
    {
        switch ((int)message)
        {
            case User32.WmLeftButtonDown:
            case User32.WmLeftButtonDoubleClick:
                if (!_isLayoutUnlocked())
                    _pressedClickCount = message == User32.WmLeftButtonDown ? 1 : 2;
                else if (_mover.BeginDrag())
                    User32.SetCapture(Handle);
                return true;

            case User32.WmMouseMove:
                _mover.OnMouseMove();
                return true;

            case User32.WmLeftButtonUp:
                OnButtonReleased();
                return true;

            case User32.WmCaptureChanged:
                _mover.CancelDrag();
                return true;

            case User32.WmSetCursor:
                User32.SetCursor(User32.LoadCursor(IntPtr.Zero, _isLayoutUnlocked() ? User32.CursorSizeAll : User32.CursorHand));
                return true;

            case User32.WmHotKey:
                return _mover.OnHotKey(wParam);

            case User32.WmDpiChanged:
                DpiMessageReceived?.Invoke(this, EventArgs.Empty);
                return true;

            default:
                return false;
        }
    }

    private void OnButtonReleased()
    {
        if (_mover.IsDragging)
        {
            _mover.EndDrag();
            User32.ReleaseCapture();
        }
        else if (_pressedClickCount > 0 && !_isLayoutUnlocked())
        {
            Clicked?.Invoke(this, _pressedClickCount == 1 ? ClickTrigger.SingleClick : ClickTrigger.DoubleClick);
        }

        _pressedClickCount = 0;
    }

    private bool IsCursorOver() => User32.GetCursorPos(out var cursor) && User32.WindowFromPoint(cursor) == Handle;

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isWanted)
            return;
        if (e.PropertyName == nameof(WidgetViewModel.IsBeingMoved))
            SetOpacity(Opacity);
        else if (string.IsNullOrEmpty(e.PropertyName))
            ShowAt(_rect);
    }

    private void UpdateClickThrough() =>
        IsClickThrough = !_isLayoutUnlocked() && _viewModel.Definition.Action.Kind == ClickActionKind.None;

    /// <summary>Rysuje obraz, jeśli się zmienił, i ustawia okno. Nie rzuca wyjątków.</summary>
    private async Task UpdatePictureAsync()
    {
        var picture = new Picture(
            _viewModel.Definition.Cutout.ImageFileName, _viewModel.Definition.Cutout.FlipHorizontal, _rect.Width, _rect.Height);
        try
        {
            if (picture == _drawn)
            {
                _requested = picture;
                WindowPositioner.SetRect(Handle, _rect);
                SetOpacity(Opacity);
                ShowWithoutActivating();
                return;
            }

            // Ten sam obraz jest już przygotowywany; trafi na bieżące miejsce.
            if (picture == _requested)
                return;
            _requested = picture;
            var pixels = await _services.RenderWorker.RunAsync(() => Render(picture));
            if (picture != _requested || Handle == IntPtr.Zero)
                return;

            _drawn = picture;
            Draw(_rect with { Width = picture.Width, Height = picture.Height }, pixels, Opacity);
            if (_isWanted)
                ShowWithoutActivating();
        }
        catch (Exception ex)
        {
            // Null pozwala spróbować ponownie przy następnym ustawianiu.
            _requested = null;
            _services.Logger.Error($"Nie udało się pokazać obrazka „{_viewModel.Definition.Name}”.", ex);
        }
    }

    private byte[] Render(Picture picture)
    {
        var bitmap = Load(picture) is { } image
            ? RenderWorker.Render(picture.Width, picture.Height, context =>
            {
                var area = new Rect(0, 0, picture.Width, picture.Height);
                if (picture.IsFlipped)
                    context.PushTransform(new ScaleTransform(-1, 1, area.Width / 2, 0));
                context.DrawImage(image, ElementLayout.Fit((double)image.PixelWidth / image.PixelHeight, area, isCovering: true));
            })
            : RenderPlaceholder(picture);

        var pixels = new byte[picture.Width * picture.Height * 4];
        bitmap.CopyPixels(pixels, picture.Width * 4, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < MinAlpha)
                pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = 0;
        }

        return pixels;
    }

    /// <returns>Null, gdy obrazka nie da się wczytać; powód zapisał już model widgeta.</returns>
    private BitmapSource? Load(Picture picture)
    {
        try
        {
            // Obraz niewiele większy od widgeta wystarcza, a dekodowanie całego zdjęcia zajmuje dużo pamięci.
            return _services.Assets.FindImage(picture.FileName) is { } path
                ? _services.Images.Load(path, 2 * Math.Max(picture.Width, picture.Height)) : null;
        }
        catch (ImageLoadException)
        {
            return null;
        }
    }

    private static BitmapSource RenderPlaceholder(Picture picture) => RenderWorker.Render(picture.Width, picture.Height, context =>
    {
        var text = new FormattedText(
            "Brak obrazka", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), Math.Max(8, picture.Width / 9.0), Brushes.White, 1)
        {
            MaxTextWidth = picture.Width, TextAlignment = TextAlignment.Center
        };
        context.DrawRoundedRectangle(BrushParser.Parse("#E6402326", Colors.DarkRed), null,
            new Rect(0, 0, picture.Width, picture.Height), 12, 12);
        context.DrawText(text, new Point(0, Math.Max(0, (picture.Height - text.Height) / 2)));
    });

    private sealed record Picture(string? FileName, bool IsFlipped, int Width, int Height);
}
