using Windows.Media.Control;

namespace Giorgio.Services;

/// <summary>Dostęp do odtwarzaczy, które zgłaszają się systemowi (te same, co przy klawiszach multimedialnych).</summary>
public sealed class MediaControlService(ImageLoaderService imageLoader, Logger logger)
{
    private Task<GlobalSystemMediaTransportControlsSessionManager>? _manager;

    /// <summary>Głośność wspólna dla wszystkich odtwarzaczy na pulpicie.</summary>
    public SpotifyVolumeService Volume { get; } = new(logger);

    /// <summary>Tworzy obserwatora dla jednego widgeta. Wywoływać z wątku UI i zwolnić razem z widgetem.</summary>
    public MediaSessionMonitor CreateMonitor() => new(this, imageLoader, logger);

    internal Task<GlobalSystemMediaTransportControlsSessionManager> GetManagerAsync()
    {
        // Nieudaną próbę ponawiamy: tuż po zalogowaniu usługa systemowa może jeszcze nie działać.
        if (_manager is null or { IsFaulted: true } or { IsCanceled: true })
            _manager = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
        return _manager;
    }
}
