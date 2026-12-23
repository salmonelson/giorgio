using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Giorgio.Services;

/// <param name="Duration">Null, gdy odtwarzacz nie podaje czasu trwania.</param>
/// <param name="PositionUpdatedAt">Chwila, której dotyczy <paramref name="Position"/>.</param>
public sealed record MediaState(
    string Title,
    string Artist,
    BitmapSource? Cover,
    bool IsPlaying,
    bool CanToggle,
    bool CanSkipPrevious,
    bool CanSkipNext,
    bool CanSeek,
    TimeSpan Position,
    TimeSpan? Duration,
    DateTimeOffset PositionUpdatedAt);

/// <summary>Śledzi sesję Spotify i steruje nią. Inne odtwarzacze i przeglądarki są pomijane. Używać z wątku UI.</summary>
public sealed class MediaSessionMonitor : IDisposable
{
    private const string SpotifyId = "spotify";
    private const int CoverPixelSize = 640;
    private const long MaxCoverBytes = 20 * 1024 * 1024;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(15);

    private readonly MediaControlService _service;
    private readonly ImageLoaderService _imageLoader;
    private readonly Logger _logger;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _retryTimer = new() { Interval = RetryDelay };

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private TrackKey? _coverKey;
    private BitmapSource? _cover;
    private bool _isRefreshing;
    private bool _refreshAgain;
    private bool _pickSession = true;
    private bool _isDisposed;

    internal MediaSessionMonitor(
        MediaControlService service, ImageLoaderService imageLoader, Logger logger)
    {
        _service = service;
        _imageLoader = imageLoader;
        _logger = logger;
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer.Stop();
            Refresh();
        };
        Refresh();
    }

    public event EventHandler? Changed;

    /// <summary>Null, gdy Spotify nie jest aktywne.</summary>
    public MediaState? State { get; private set; }

    public Task TogglePlayPauseAsync() => SendAsync(session => session.TryTogglePlayPauseAsync());

    public Task SkipNextAsync() => SendAsync(session => session.TrySkipNextAsync());

    public Task SkipPreviousAsync() => SendAsync(session => session.TrySkipPreviousAsync());

    /// <param name="position">Czas od początku utworu.</param>
    /// <returns>False, gdy odtwarzacz nie przyjął zmiany.</returns>
    public Task<bool> SeekAsync(TimeSpan position) => SendAsync(session =>
        session.TryChangePlaybackPositionAsync(((session.GetTimelineProperties()?.StartTime ?? TimeSpan.Zero) + position).Ticks));

    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        _retryTimer.Stop();
        SetSession(null);
        if (_manager is not null)
        {
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager = null;
        }
    }

    private async Task<bool> SendAsync(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command)
    {
        if (_session is not { } session)
            return false;
        try
        {
            return await command(session).AsTask().WaitAsync(CallTimeout);
        }
        catch (Exception ex)
        {
            // Odtwarzacz mógł się właśnie zamknąć; o nowym stanie powiadomi zdarzenie.
            _logger.Warning("Odtwarzacz nie wykonał polecenia.", ex);
            return false;
        }
    }

    // Zdarzenia WinRT przychodzą z wątków puli.
    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) =>
        PostRefresh(pickSession: true);

    private void OnMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => PostRefresh(pickSession: false);

    private void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => PostRefresh(pickSession: false);

    private void OnTimelinePropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => PostRefresh(pickSession: false);

    private void PostRefresh(bool pickSession) => _dispatcher.BeginInvoke(() =>
    {
        _pickSession |= pickSession;
        Refresh();
    });

    private async void Refresh()
    {
        _refreshAgain = true;
        if (_isRefreshing)
            return;

        _isRefreshing = true;
        while (_refreshAgain && !_isDisposed)
        {
            _refreshAgain = false;
            MediaState? state = null;
            try
            {
                state = await ReadStateAsync();
            }
            catch (Exception ex)
            {
                // Zamykany odtwarzacz zgłasza różne błędy COM. Ponawiamy, żeby widget nie utknął w pustym stanie.
                _logger.Warning("Nie udało się odczytać stanu odtwarzacza.", ex);
                _pickSession = true;
                if (!_isDisposed)
                    _retryTimer.Start();
            }

            if (_isDisposed)
                break;
            State = state;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        _isRefreshing = false;
    }

    private async Task<MediaState?> ReadStateAsync()
    {
        if (_manager is null)
        {
            var manager = await _service.GetManagerAsync().WaitAsync(CallTimeout);
            if (_isDisposed)
                return null;
            _manager = manager;
            _manager.SessionsChanged += OnSessionsChanged;
        }

        if (_pickSession)
        {
            _pickSession = false;
            SetSession(FindSpotify(_manager));
        }

        if (_session is not { } session)
            return null;

        var media = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(CallTimeout);
        // Sesja istnieje już przy włączaniu odtwarzacza, zanim wiadomo, co jest odtwarzane.
        if (_isDisposed || media is null || (string.IsNullOrWhiteSpace(media.Title) && string.IsNullOrWhiteSpace(media.Artist)))
            return null;

        await UpdateCoverAsync(new TrackKey(media.Title, media.Artist, media.AlbumTitle), media.Thumbnail);
        if (_isDisposed)
            return null;

        var playback = session.GetPlaybackInfo();
        var controls = playback?.Controls;
        var timeline = session.GetTimelineProperties();
        var duration = timeline is null ? TimeSpan.Zero : timeline.EndTime - timeline.StartTime;
        return new MediaState(
            media.Title ?? "",
            media.Artist ?? "",
            _cover,
            playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            controls is not null && (controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled),
            controls?.IsPreviousEnabled == true,
            controls?.IsNextEnabled == true,
            controls?.IsPlaybackPositionEnabled == true && duration > TimeSpan.Zero,
            timeline is null ? TimeSpan.Zero : timeline.Position - timeline.StartTime,
            duration > TimeSpan.Zero ? duration : null,
            timeline?.LastUpdatedTime ?? DateTimeOffset.Now);
    }

    private GlobalSystemMediaTransportControlsSession? FindSpotify(GlobalSystemMediaTransportControlsSessionManager manager) =>
        manager.GetSessions().FirstOrDefault(session =>
            session.SourceAppUserModelId?.Contains(SpotifyId, StringComparison.OrdinalIgnoreCase) == true);

    private void SetSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
        }

        _session = session;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            _session.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
        }
    }

    /// <summary>Dekoduje okładkę raz na utwór. Brakującą próbuje pobrać ponownie, bo często dociera po tytule.</summary>
    private async Task UpdateCoverAsync(TrackKey key, IRandomAccessStreamReference? thumbnail)
    {
        if (key == _coverKey && _cover is not null)
            return;

        BitmapSource? cover = null;
        if (thumbnail is not null)
        {
            try
            {
                using var source = await thumbnail.OpenReadAsync().AsTask().WaitAsync(CallTimeout);
                if (source.Size is > 0 and <= MaxCoverBytes)
                {
                    using var memory = new MemoryStream();
                    using (var stream = source.AsStreamForRead())
                        await stream.CopyToAsync(memory);
                    cover = await Task.Run(() => SpotifyCover.RemoveLogo(_imageLoader.Load(memory, CoverPixelSize)));
                }
            }
            catch (Exception ex)
            {
                _logger.Warning("Nie udało się wczytać okładki.", ex);
            }
        }

        (_coverKey, _cover) = (key, cover);
    }

    private sealed record TrackKey(string? Title, string? Artist, string? Album);
}
