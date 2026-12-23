using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Giorgio.Interop;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;

namespace Giorgio.Views;

/// <summary>Okno zwykłego widgeta: kształt z elementami, efektem i żywą treścią.</summary>
public partial class WidgetWindow : Window, IWidgetWindow
{
    private readonly WidgetViewModel _viewModel;
    private readonly Func<bool> _isLayoutUnlocked;
    private readonly DesktopZOrder _zOrder;
    private readonly WidgetMover _mover;
    private int _pressedClickCount;

    public WidgetWindow(WidgetViewModel viewModel, Func<bool> isLayoutUnlocked)
    {
        _viewModel = viewModel;
        _isLayoutUnlocked = isLayoutUnlocked;
        InitializeComponent();
        DataContext = viewModel;

        Handle = new WindowInteropHelper(this).EnsureHandle();
        _zOrder = new DesktopZOrder(Handle);
        _mover = new WidgetMover(Handle, isLayoutUnlocked, () => IsMouseOver);
        _mover.Moving += (_, move) => Moving?.Invoke(this, move);
        _mover.Cancelled += (_, e) => MoveCancelled?.Invoke(this, e);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                _mover.StopNudging();
        };

        // TOOLWINDOW: brak w Alt+Tab. NOACTIVATE: kliknięcie nie zabiera fokusu aplikacji, w której się pracuje.
        var style = User32.GetWindowLongPtr(Handle, User32.GwlExStyle);
        User32.SetWindowLongPtr(Handle, User32.GwlExStyle, style | User32.WsExToolWindow | User32.WsExNoActivate);
        HwndSource.FromHwnd(Handle)!.AddHook(WndProc);
    }

    public event EventHandler<ClickTrigger>? Clicked;
    public event EventHandler<WidgetMove>? Moving;
    public event EventHandler? MoveCancelled;
    public event EventHandler? DpiMessageReceived;

    public IntPtr Handle { get; }
    public bool IsBeingMoved => _mover.IsMoving;

    public void ShowAt(PixelRect rect)
    {
        WindowPositioner.SetRect(Handle, rect);
        if (IsVisible)
            return;

        Show();
        // WPF przy pierwszym pokazaniu narzuca własny domyślny rozmiar.
        WindowPositioner.SetRect(Handle, rect);
        RestoreZOrder();
    }

    public bool RestoreZOrder() => _zOrder.Restore();

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        Cursor = _isLayoutUnlocked() ? Cursors.SizeAll
            : _viewModel.Definition.Action.Kind != ClickActionKind.None
                || _viewModel.Definition.Animations.Exists(animation => animation.Trigger == AnimationTrigger.Click) ? Cursors.Hand
            : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // Kliknięcia przycisków wewnątrz widgeta (np. odtwarzacza) są już obsłużone i tu nie docierają.
        _pressedClickCount = e.ClickCount;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!_isLayoutUnlocked())
            return;

        // Przy odblokowanych pozycjach cały widget służy do przeciągania, razem ze swoimi przyciskami.
        e.Handled = true;
        if (CaptureMouse() && !_mover.BeginDrag())
            ReleaseMouseCapture();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mover.OnMouseMove();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mover.IsDragging)
        {
            _mover.EndDrag();
            ReleaseMouseCapture();
        }
        else if (_pressedClickCount > 0 && !_isLayoutUnlocked())
        {
            View.PlayClickAnimations();
            Clicked?.Invoke(this, _pressedClickCount == 1 ? ClickTrigger.SingleClick : ClickTrigger.DoubleClick);
        }

        _pressedClickCount = 0;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_mover.IsDragging)
            _pressedClickCount = 0;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _mover.CancelDrag();
    }

    protected override void OnClosed(EventArgs e)
    {
        _mover.StopNudging();
        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case User32.WmWindowPosChanging:
                _zOrder.OnPositionChanging(lParam);
                break;

            case User32.WmDpiChanged:
                DpiMessageReceived?.Invoke(this, EventArgs.Empty);
                break;

            case User32.WmHotKey:
                handled = _mover.OnHotKey(wParam);
                break;
        }

        return IntPtr.Zero;
    }
}
