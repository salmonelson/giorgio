using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using Giorgio.Models;

namespace Giorgio.Controls;

/// <summary>
/// Odmierza postęp animacji jednego widoku. Zmiana kierunku w połowie zaczyna się od bieżącego miejsca,
/// a gdy nic się nie porusza, obiekt nie zużywa czasu procesora.
/// </summary>
public sealed class WidgetAnimator
{
    private static readonly TimeSpan HoverPreviewHold = TimeSpan.FromSeconds(0.8);
    private static readonly TimeSpan MaxPreviewHold = TimeSpan.FromSeconds(2);

    private readonly Dictionary<Guid, Track> _tracks = [];
    private readonly Action _updated;
    private bool _isHovered;
    private bool _isRunning;
    private long _lastFrame;

    /// <param name="updated">Wywoływane przed narysowaniem klatki, w której zmienił się postęp.</param>
    public WidgetAnimator(Action updated) => _updated = updated;

    /// <summary>Dopasowuje się do zmienionych ustawień bez przerywania trwających animacji.</summary>
    public void Sync(IReadOnlyList<AnimationConfig> animations)
    {
        foreach (var id in _tracks.Keys.Except(animations.Select(animation => animation.Id)).ToList())
        {
            _tracks[id].HoldTimer?.Stop();
            _tracks.Remove(id);
        }

        foreach (var animation in animations)
        {
            if (_tracks.TryGetValue(animation.Id, out var track))
                track.Config = animation;
            else
                _tracks.Add(animation.Id, new Track(animation));
        }

        Run();
    }

    public void SetHovered(bool isHovered)
    {
        _isHovered = isHovered;
        Run();
    }

    /// <summary>Uruchamia animacje przypisane do kliknięcia, a trwające przedłuża.</summary>
    public void Click()
    {
        foreach (var track in _tracks.Values.Where(track => track.Config.Trigger == AnimationTrigger.Click))
            Hold(track, TimeSpan.FromSeconds(track.Config.HoldSeconds));
        Run();
    }

    /// <summary>Pokazuje jedną animację niezależnie od tego, co ją normalnie uruchamia.</summary>
    /// <param name="fromStart">Zaczyna od stanu spoczynku, żeby było widać całą drogę.</param>
    public void Preview(Guid animationId, bool fromStart)
    {
        if (!_tracks.TryGetValue(animationId, out var track))
            return;
        var hold = track.Config.Trigger == AnimationTrigger.Hover
            ? HoverPreviewHold : TimeSpan.FromSeconds(track.Config.HoldSeconds);
        Hold(track, hold < MaxPreviewHold ? hold : MaxPreviewHold);
        if (fromStart)
            track.Restart(0, 0);
        Run();
    }

    /// <summary>Przerywa wszystko i wraca do stanu spoczynku.</summary>
    public void Reset()
    {
        _isHovered = false;
        foreach (var track in _tracks.Values)
        {
            track.HoldTimer?.Stop();
            track.IsHeld = false;
            track.Restart(0, 0);
        }

        Stop();
    }

    /// <returns>Stopień zmiany: 0 w spoczynku, 1 na końcu; sprężyste tempo na chwilę wychodzi poza ten zakres.</returns>
    public double GetProgress(AnimationConfig animation) =>
        _tracks.TryGetValue(animation.Id, out var track) ? track.Value : 0;

    private static void Hold(Track track, TimeSpan duration)
    {
        track.IsHeld = true;
        track.HoldDuration = duration;
        // Kliknięcie w trakcie oczekiwania na powrót odlicza czas od nowa.
        track.HoldTimer?.Stop();
        track.HoldTimer = null;
    }

    private void Run()
    {
        if (_isRunning || !_tracks.Values.Any(NeedsFrame))
            return;
        _isRunning = true;
        _lastFrame = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRendering;
    }

    private void Stop()
    {
        if (!_isRunning)
            return;
        _isRunning = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds;
        _lastFrame = now;

        var hasChanged = false;
        foreach (var track in _tracks.Values)
        {
            var target = GetTarget(track);
            if (track.Target != target)
                track.Restart(track.Value, target);
            hasChanged |= track.Advance(elapsed);
            if (track is { IsHeld: true, Target: 1, IsMoving: false, HoldTimer: null })
                StartHoldTimer(track);
        }

        if (!_tracks.Values.Any(NeedsFrame))
            Stop();
        if (hasChanged)
            _updated();
    }

    private void StartHoldTimer(Track track)
    {
        var timer = new DispatcherTimer { Interval = track.HoldDuration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            track.HoldTimer = null;
            track.IsHeld = false;
            Run();
        };
        track.HoldTimer = timer;
        timer.Start();
    }

    private double GetTarget(Track track) =>
        track.IsHeld || (_isHovered && track.Config.Trigger == AnimationTrigger.Hover) ? 1 : 0;

    private bool NeedsFrame(Track track) =>
        track.IsMoving || track.Target != GetTarget(track) || track is { IsHeld: true, HoldTimer: null };

    private sealed class Track(AnimationConfig config)
    {
        public AnimationConfig Config { get; set; } = config;
        public double Value { get; private set; }
        public double Target { get; private set; }
        public bool IsMoving { get; private set; }

        /// <summary>Animacja pozostaje włączona, dopóki nie minie <see cref="HoldDuration"/> od jej zakończenia.</summary>
        public bool IsHeld { get; set; }
        public TimeSpan HoldDuration { get; set; }
        public DispatcherTimer? HoldTimer { get; set; }

        private double _start;
        private double _elapsed;

        /// <summary>
        /// Zaczyna drogę do nowego celu od bieżącej wartości, więc przerwana animacja nigdy nie przeskakuje.
        /// </summary>
        public void Restart(double start, double target)
        {
            (_start, Value, Target, _elapsed) = (start, start, target, 0);
            IsMoving = start != target;
        }

        /// <returns>True, gdy wartość mogła się zmienić.</returns>
        public bool Advance(double seconds)
        {
            if (!IsMoving)
                return false;
            _elapsed += seconds;
            // Krótsza droga po przerwaniu trwa odpowiednio krócej.
            var time = _elapsed / (Config.DurationSeconds * Math.Min(1, Math.Abs(Target - _start)));
            var curve = Target > 0 || Config.HasSameCurves ? Config.Curve : Config.ReturnCurve;
            IsMoving = time < 1;
            Value = IsMoving ? _start + (Target - _start) * curve.Evaluate(time) : Target;
            return true;
        }
    }
}
