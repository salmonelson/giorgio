using System.Windows.Threading;
using Giorgio.Interop;

namespace Giorgio.Views;

/// <summary>Przesuwanie widgeta myszą i strzałkami. Wspólne dla obu rodzajów okien widgetów.</summary>
internal sealed class WidgetMover
{
    private const int LargeNudgePx = 10;
    private static readonly TimeSpan NudgePollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan NudgeCommitDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>Bez tego limitu kursor pozostawiony nad widgetem blokowałby strzałki w innych programach.</summary>
    private static readonly TimeSpan NudgeIdleTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Strzałki może w danej chwili przechwytywać tylko jeden widget.</summary>
    private static WidgetMover? s_nudgeOwner;

    private readonly IntPtr _window;
    private readonly Func<bool> _isUnlocked;
    private readonly Func<bool> _isCursorOver;
    private readonly DispatcherTimer _nudgeTimer = new() { Interval = NudgePollInterval };
    private User32.Point? _dragStart;
    private bool _hasDragMoved;
    private (int X, int Y) _pendingNudge;
    private User32.Point? _cursorAtNudge;
    private DateTime _lastNudgeUtc;
    private DateTime _lastActivityUtc;
    private bool _hasPendingNudge;

    /// <param name="window">Uchwyt okna; odbiera ono skróty klawiszowe.</param>
    /// <param name="isUnlocked">Czy pozycje widgetów są odblokowane.</param>
    /// <param name="isCursorOver">Czy kursor jest nad widgetem.</param>
    public WidgetMover(IntPtr window, Func<bool> isUnlocked, Func<bool> isCursorOver)
    {
        _window = window;
        _isUnlocked = isUnlocked;
        _isCursorOver = isCursorOver;
        _nudgeTimer.Tick += (_, _) => OnNudgeTimerTick();
    }

    public event EventHandler<WidgetMove>? Moving;
    public event EventHandler? Cancelled;

    public bool IsDragging => _dragStart is not null;
    public bool IsMoving => IsDragging || _hasPendingNudge;

    /// <returns>False, gdy przeciągania nie da się rozpocząć.</returns>
    public bool BeginDrag()
    {
        CommitNudge();
        if (!User32.GetCursorPos(out var cursor))
            return false;
        _dragStart = cursor;
        _hasDragMoved = false;
        return true;
    }

    /// <summary>Obsługuje ruch myszy nad oknem albo w trakcie przeciągania.</summary>
    public void OnMouseMove()
    {
        if (_isUnlocked())
            StartNudging();
        if (GetDragOffset() is not { } offset || (offset == default && !_hasDragMoved))
            return;
        _hasDragMoved = true;
        Moving?.Invoke(this, new WidgetMove(offset.X, offset.Y, CanSnap: true, IsFinished: false));
    }

    public void EndDrag()
    {
        var offset = GetDragOffset();
        _dragStart = null;
        if (_hasDragMoved && offset is { } final)
            Moving?.Invoke(this, new WidgetMove(final.X, final.Y, CanSnap: true, IsFinished: true));
    }

    /// <summary>Przerywa przeciąganie bez zapisywania położenia.</summary>
    public void CancelDrag()
    {
        if (!IsDragging)
            return;
        _dragStart = null;
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Przechwytuje strzałki na czas najechania. Widget nie przejmuje fokusu, więc zwykła obsługa klawiatury
    /// by nie zadziałała, a aktywowanie okna samym ruchem myszy przeszkadzałoby w pracy.
    /// </summary>
    public void StartNudging()
    {
        _lastActivityUtc = DateTime.UtcNow;
        if (s_nudgeOwner == this)
            return;

        s_nudgeOwner?.StopNudging();
        s_nudgeOwner = this;
        _cursorAtNudge = null;
        ArrowHotKeys.Register(_window);
        _nudgeTimer.Start();
    }

    public void StopNudging()
    {
        if (s_nudgeOwner != this)
            return;

        s_nudgeOwner = null;
        _nudgeTimer.Stop();
        ArrowHotKeys.Unregister(_window);
        CommitNudge();
    }

    /// <summary>Obsługa WM_HOTKEY.</summary>
    /// <returns>True, gdy był to klawisz strzałki.</returns>
    public bool OnHotKey(IntPtr hotKeyId)
    {
        if (ArrowHotKeys.Decode(hotKeyId) is not { } arrow)
            return false;
        if (IsDragging || !_isUnlocked())
            return true;

        var step = arrow.IsLarge ? LargeNudgePx : 1;
        _pendingNudge = (_pendingNudge.X + arrow.X * step, _pendingNudge.Y + arrow.Y * step);
        _hasPendingNudge = true;
        _lastNudgeUtc = _lastActivityUtc = DateTime.UtcNow;
        _cursorAtNudge = User32.GetCursorPos(out var cursor) ? cursor : null;
        Moving?.Invoke(this, new WidgetMove(_pendingNudge.X, _pendingNudge.Y, CanSnap: false, IsFinished: false));
        return true;
    }

    private (int X, int Y)? GetDragOffset() => _dragStart is { } start && User32.GetCursorPos(out var cursor)
        ? (cursor.X - start.X, cursor.Y - start.Y) : null;

    private void OnNudgeTimerTick()
    {
        if (_hasPendingNudge && DateTime.UtcNow - _lastNudgeUtc >= NudgeCommitDelay)
            CommitNudge();

        // Mały widget może wyjechać spod nieruchomego kursora; dopóki mysz stoi, nadal słucha strzałek.
        var hasCursorMoved = _cursorAtNudge is not { } last
            || !User32.GetCursorPos(out var cursor) || cursor.X != last.X || cursor.Y != last.Y;
        var isIdle = DateTime.UtcNow - _lastActivityUtc >= NudgeIdleTimeout;
        if (isIdle || !_isUnlocked() || (!_isCursorOver() && hasCursorMoved))
            StopNudging();
    }

    /// <summary>Zapisuje położenie raz po serii naciśnięć, a nie po każdym z nich.</summary>
    private void CommitNudge()
    {
        if (!_hasPendingNudge)
            return;
        var (x, y) = _pendingNudge;
        _hasPendingNudge = false;
        _pendingNudge = default;
        Moving?.Invoke(this, new WidgetMove(x, y, CanSnap: false, IsFinished: true));
    }
}
