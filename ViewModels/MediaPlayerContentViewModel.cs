using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Bieżący utwór i sterowanie odtwarzaczem.</summary>
public sealed partial class MediaPlayerContentViewModel : ObservableObject, IDisposable
{
    private const double SampleProgress = 0.4;
    private const double SampleVolume = 0.7;
    private static readonly TimeSpan SeekStep = TimeSpan.FromSeconds(15);
    private const string EmptyMessage = "Spotify nic teraz nie odtwarza";

    /// <summary>Tyle czekamy, aż odtwarzacz potwierdzi przewinięcie, zanim znów uwierzymy jego położeniu.</summary>
    private static readonly TimeSpan SeekTimeout = TimeSpan.FromSeconds(3);

    private readonly MediaSessionMonitor _monitor;
    private readonly ClickActionService _clickActions;
    private readonly SpotifyVolumeService _volume;
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly bool _showSample;
    private IDisposable? _volumeWatch;
    private string? _fontName;
    private MediaState? _state;
    private double? _draggedProgress;
    private (TimeSpan Position, DateTimeOffset Time)? _seek;

    /// <param name="showSample">Gdy nic nie gra, pokazuje przykładowy utwór, żeby było widać układ.</param>
    public MediaPlayerContentViewModel(WidgetServices services, bool showSample)
    {
        _clickActions = services.ClickActions;
        _showSample = showSample;
        Message = EmptyMessage;
        if (showSample)
            Progress = SampleProgress;

        _progressTimer.Tick += (_, _) => UpdateProgress();
        _monitor = services.Media.CreateMonitor();
        _monitor.Changed += OnMonitorChanged;
        _volume = services.Media.Volume;
        _volume.Changed += OnVolumeChanged;
    }

    /// <summary>Zmienił się wygląd albo układ części.</summary>
    public event EventHandler? StyleChanged;

    public Brush Foreground { get; private set; } = Brushes.White;
    public IReadOnlyDictionary<ContentColor, Brush> PartColors { get; private set; } = new Dictionary<ContentColor, Brush>();
    public Brush? ButtonsBack { get; private set; }
    public Brush? ProgressBack { get; private set; }
    public FontFamily FontFamily { get; private set; } = FontCatalog.Find(null);
    public IReadOnlyList<MediaPart> Parts { get; private set; } = [];

    public bool HasTrack => _state is not null || _showSample;
    public string Title => _state?.Title ?? (_showSample ? "Tytuł utworu" : "");
    public string Artist => _state?.Artist ?? (_showSample ? "Wykonawca" : "");
    public bool IsPlaying => _state?.IsPlaying == true;
    public bool HasProgress => _state is null ? _showSample : _state.Duration is not null;
    public bool CanSeek => _state?.CanSeek == true;
    public BitmapSource? Cover => _state?.Cover;

    private bool IsSample => _state is null && _showSample;
    public bool HasVolume => IsSample || _volume.Current is not null;

    /// <summary>Głośność 0..1; wyciszenie wygląda jak zero.</summary>
    public double Volume => IsSample ? SampleVolume : _volume.Current is { IsMuted: false } volume ? volume.Level : 0;

    /// <summary>Znak głośnika z czcionki Segoe MDL2 Assets.</summary>
    public string VolumeGlyph => !IsSample && _volume.Current is { IsMuted: true } ? "\uE74F"
        : Volume switch { <= 0 => "\uE992", < 0.34 => "\uE993", < 0.67 => "\uE994", _ => "\uE995" };

    /// <summary>Postęp utworu, 0..1.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string Message { get; private set; }

    public void ApplyStyle(WidgetDefinition widget, IReadOnlyList<MediaPart> parts)
    {
        Foreground = BrushParser.Parse(widget.TextColor, Colors.White);
        PartColors = ContentColors.CreateBrushes(widget);
        ButtonsBack = CreateBack(widget.Media.ButtonsBackColor);
        ProgressBack = CreateBack(widget.Media.ProgressBackColor);
        if (_fontName != widget.Media.FontFamily)
            FontFamily = FontCatalog.Find(_fontName = widget.Media.FontFamily);
        Parts = parts;
        UpdateVolumeWatch();
        OnPropertyChanged(nameof(Foreground));
        OnPropertyChanged(nameof(FontFamily));
        StyleChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Pokazuje na pasku miejsce wskazane myszą; odtwarzacz dowiaduje się o nim dopiero po puszczeniu.</summary>
    /// <param name="progress">Położenie w utworze, 0..1.</param>
    public void DragProgress(double progress)
    {
        if (!CanSeek)
            return;
        _draggedProgress = Math.Clamp(progress, 0, 1);
        UpdateProgress();
    }

    public void CancelProgressDrag()
    {
        _draggedProgress = null;
        UpdateProgress();
    }

    /// <summary>Przewija utwór do miejsca, w którym puszczono pasek.</summary>
    public async Task CommitProgressDragAsync()
    {
        // Utwór mógł się zmienić w trakcie przeciągania i przerwać je.
        if (_draggedProgress is not { } progress || _state?.Duration is not { } duration)
            return;
        _draggedProgress = null;
        await SeekToAsync(duration * progress);
    }

    /// <param name="level">Głośność 0..1.</param>
    public void SetVolume(double level) => _volume.Set(new AppVolume(level, IsMuted: false));

    private async Task SeekToAsync(TimeSpan position)
    {
        var seek = (position, DateTimeOffset.Now);
        _seek = seek;
        UpdateProgress();
        if (!await _monitor.SeekAsync(position) && _seek == seek)
        {
            _seek = null;
            UpdateProgress();
        }
    }

    private static Brush? CreateBack(string? color) => color is null ? null : BrushParser.Parse(color, Colors.Black);

    public void Dispose()
    {
        _progressTimer.Stop();
        _volume.Changed -= OnVolumeChanged;
        _volumeWatch?.Dispose();
        _monitor.Changed -= OnMonitorChanged;
        _monitor.Dispose();
    }

    [RelayCommand(CanExecute = nameof(CanToggle))]
    private Task TogglePlayPauseAsync() => _monitor.TogglePlayPauseAsync();

    [RelayCommand(CanExecute = nameof(CanSkipNext))]
    private Task SkipNextAsync() => _monitor.SkipNextAsync();

    [RelayCommand(CanExecute = nameof(CanSkipPrevious))]
    private Task SkipPreviousAsync() => _monitor.SkipPreviousAsync();

    [RelayCommand(CanExecute = nameof(CanSkipTime), AllowConcurrentExecutions = true)]
    private Task SeekBackAsync() => SeekByAsync(-SeekStep);

    [RelayCommand(CanExecute = nameof(CanSkipTime), AllowConcurrentExecutions = true)]
    private Task SeekForwardAsync() => SeekByAsync(SeekStep);

    private Task SeekByAsync(TimeSpan step)
    {
        if (_state is not { Duration: { } duration } || _draggedProgress is not null)
            return Task.CompletedTask;
        UpdateProgress();
        // Od miejsca na pasku, więc kolejne kliknięcia sumują się, zanim odtwarzacz potwierdzi pierwsze.
        var target = duration * Progress + step;
        return SeekToAsync(target < TimeSpan.Zero ? TimeSpan.Zero : target > duration ? duration : target);
    }

    [RelayCommand]
    private void ToggleMute()
    {
        if (_volume.Current is { } volume)
            _volume.Set(volume with { IsMuted = !volume.IsMuted });
    }

    private void OnVolumeChanged(object? sender, EventArgs e) => NotifyVolume();

    private void NotifyVolume()
    {
        OnPropertyChanged(nameof(HasVolume));
        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(VolumeGlyph));
    }

    /// <summary>Głośność sprawdzamy tylko wtedy, gdy ktoś ją widzi.</summary>
    private void UpdateVolumeWatch()
    {
        var isNeeded = _state is not null && Parts.Any(part => part is { Kind: MediaPartKind.Volume, IsVisible: true });
        if (isNeeded)
        {
            _volumeWatch ??= _volume.Watch();
        }
        else
        {
            _volumeWatch?.Dispose();
            _volumeWatch = null;
        }
    }

    [RelayCommand]
    private async Task OpenSpotifyAsync() =>
        Message = await _clickActions.ExecuteAsync(new ActionConfig { Kind = ClickActionKind.OpenSpotify }) ?? EmptyMessage;

    private bool CanToggle() => _state?.CanToggle ?? _showSample;
    private bool CanSkipTime() => _state?.CanSeek ?? _showSample;
    private bool CanSkipNext() => _state?.CanSkipNext ?? _showSample;
    private bool CanSkipPrevious() => _state?.CanSkipPrevious ?? _showSample;

    private void OnMonitorChanged(object? sender, EventArgs e)
    {
        var previous = _state;
        _state = _monitor.State;
        if ((previous?.Title, previous?.Artist, previous?.Duration) != (_state?.Title, _state?.Artist, _state?.Duration) || !CanSeek)
        {
            _draggedProgress = null;
            _seek = null;
        }

        OnPropertyChanged(nameof(HasTrack));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(HasProgress));
        OnPropertyChanged(nameof(CanSeek));
        if (!ReferenceEquals(previous?.Cover, _state?.Cover))
            OnPropertyChanged(nameof(Cover));
        TogglePlayPauseCommand.NotifyCanExecuteChanged();
        SkipNextCommand.NotifyCanExecuteChanged();
        SkipPreviousCommand.NotifyCanExecuteChanged();
        SeekBackCommand.NotifyCanExecuteChanged();
        SeekForwardCommand.NotifyCanExecuteChanged();
        UpdateVolumeWatch();
        NotifyVolume();

        UpdateProgress();
        if (HasProgress && IsPlaying)
            _progressTimer.Start();
        else
            _progressTimer.Stop();
    }

    /// <summary>Odtwarzacz podaje położenie co kilka sekund, więc w międzyczasie doliczamy upływ czasu.</summary>
    private void UpdateProgress()
    {
        if (_state is not { Duration: { } duration } state)
        {
            Progress = _state is null && _showSample ? SampleProgress : 0;
            return;
        }

        if (_draggedProgress is { } dragged)
        {
            Progress = dragged;
            return;
        }

        var now = DateTimeOffset.Now;
        // Odtwarzacz potwierdza przewinięcie z opóźnieniem i do tego czasu podaje dawne położenie.
        if (_seek is { } sent && (now - sent.Time > SeekTimeout
            || (state.PositionUpdatedAt >= sent.Time && (state.Position - sent.Position).Duration() < SeekTimeout)))
        {
            _seek = null;
        }

        var (position, updatedAt) = _seek ?? (state.Position, state.PositionUpdatedAt);
        var elapsed = now - updatedAt;
        // Część odtwarzaczy nie podaje chwili pomiaru (rok 1601) albo podaje ją błędnie.
        if (state.IsPlaying && elapsed > TimeSpan.Zero && elapsed < duration)
            position += elapsed;
        Progress = Math.Clamp(position / duration, 0, 1);
    }
}
