using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Giorgio.Interop;

namespace Giorgio.Services;

/// <param name="Level">Głośność 0..1.</param>
public sealed record AppVolume(double Level, bool IsMuted);

/// <summary>
/// Głośność Spotify w mikserze Windows. Własnego suwaka Spotify nie udostępnia innym programom.
/// Działa tylko wtedy, gdy ktoś jej używa (<see cref="Watch"/>). Używać z wątku UI.
/// </summary>
public sealed class SpotifyVolumeService
{
    /// <summary>Głośność można też zmienić w mikserze, a Spotify zgłasza się tam dopiero, gdy coś zagra.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly Logger _logger;
    private readonly string _processName;
    private readonly DispatcherTimer _timer = new() { Interval = PollInterval };
    private int _watcherCount;
    private int _changeCount;
    private AppVolume? _unsent;
    private bool _isBusy;
    private bool _hasFailed;

    public SpotifyVolumeService(Logger logger, string processName = "Spotify")
    {
        _logger = logger;
        _processName = processName;
        _timer.Tick += (_, _) => Refresh();
    }

    public event EventHandler? Changed;

    /// <summary>Null, gdy Spotify jeszcze nic nie odtworzyło i nie ma go w mikserze.</summary>
    public AppVolume? Current { get; private set; }

    public IDisposable Watch()
    {
        if (_watcherCount++ == 0)
        {
            _timer.Start();
            Refresh();
        }

        return new Watcher(this);
    }

    public void Set(AppVolume volume)
    {
        if (Current is null)
            return;
        _changeCount++;
        _unsent = volume with { Level = Math.Clamp(volume.Level, 0, 1) };
        Show(_unsent);
        Refresh();
    }

    /// <summary>Wysyła ostatnią zmianę i odczytuje stan. Przeciąganie suwaka daje wiele zmian, a liczy się tylko najnowsza.</summary>
    private async void Refresh()
    {
        if (_isBusy)
            return;
        _isBusy = true;
        try
        {
            do
            {
                var (volume, change) = (_unsent, _changeCount);
                _unsent = null;
                var result = await Task.Run(() => Access(volume));
                // Starszy odczyt cofnąłby suwak, który użytkownik właśnie przesuwa.
                if (change == _changeCount)
                    Show(result);
            }
            while (_unsent is not null);
            _hasFailed = false;
        }
        catch (Exception ex)
        {
            // Np. wyłączona usługa dźwięku; jeden wpis zamiast wpisu co dwie sekundy.
            if (!_hasFailed)
                _logger.Warning("Nie udało się odczytać głośności Spotify.", ex);
            _hasFailed = true;
            Show(null);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void Show(AppVolume? volume)
    {
        if (volume == Current)
            return;
        Current = volume;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <param name="change">Null: tylko odczyt.</param>
    private AppVolume? Access(AppVolume? change)
    {
        AppVolume? found = null;
        var isActiveFound = false;
        var enumerator = (CoreAudio.IDeviceEnumerator)new CoreAudio.DeviceEnumerator();
        CoreAudio.IDeviceCollection? devices = null;
        try
        {
            // Wszystkie urządzenia, bo Spotify może grać na innym niż domyślne.
            devices = enumerator.EnumAudioEndpoints(CoreAudio.Render, CoreAudio.ActiveDevices);
            for (var i = devices.GetCount() - 1; i >= 0; i--)
                AccessDevice(devices, i, change, ref found, ref isActiveFound);
        }
        finally
        {
            Release(devices);
            Release(enumerator);
        }

        return found;
    }

    private void AccessDevice(CoreAudio.IDeviceCollection devices, int index, AppVolume? change, ref AppVolume? found, ref bool isActiveFound)
    {
        CoreAudio.IDevice? device = null;
        CoreAudio.ISessionManager? manager = null;
        CoreAudio.ISessionEnumerator? sessions = null;
        try
        {
            device = devices.Item(index);
            manager = (CoreAudio.ISessionManager)device.Activate(typeof(CoreAudio.ISessionManager).GUID, CoreAudio.ClsCtxAll, IntPtr.Zero);
            sessions = manager.GetSessionEnumerator();
            for (var i = sessions.GetCount() - 1; i >= 0; i--)
            {
                var session = sessions.GetSession(i);
                try
                {
                    var control = (CoreAudio.ISessionControl)session;
                    var state = control.GetState();
                    if (state == CoreAudio.SessionExpired || control.GetProcessId(out var processId) < 0 || !IsSpotify(processId))
                        continue;
                    var volume = (CoreAudio.ISimpleVolume)session;
                    if (change is not null)
                    {
                        volume.SetMasterVolume((float)change.Level, IntPtr.Zero);
                        volume.SetMute(change.IsMuted, IntPtr.Zero);
                    }

                    // Na nieużywanym urządzeniu mogła zostać dawna sesja z inną głośnością.
                    if (found is null || (!isActiveFound && state == CoreAudio.SessionActive))
                        found = new AppVolume(Math.Round(volume.GetMasterVolume(), 3), volume.GetMute());
                    isActiveFound |= state == CoreAudio.SessionActive;
                }
                finally
                {
                    Release(session);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException)
        {
            // Urządzenie właśnie odłączono; pozostałe nadal działają.
        }
        finally
        {
            Release(sessions);
            Release(manager);
            Release(device);
        }
    }

    private bool IsSpotify(uint processId)
    {
        if (processId == 0)
            return false;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName.Equals(_processName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false; // Proces właśnie się zakończył.
        }
    }

    private static void Release(object? instance)
    {
        if (instance is not null)
            Marshal.ReleaseComObject(instance);
    }

    private sealed class Watcher(SpotifyVolumeService service) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            if (--service._watcherCount == 0)
                service._timer.Stop();
        }
    }
}
