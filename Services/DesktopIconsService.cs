using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Giorgio.Interop;
using Giorgio.Models;

namespace Giorgio.Services;

/// <param name="Image">Ikony z podpisami na przezroczystym tle, piksel w piksel.</param>
public sealed record MonitorIcons(string MonitorId, PixelRect BoundsPx, BitmapSource Image);

/// <summary>
/// Obraz ikon pulpitu. System potrafi pokazać je przez przezroczyste okno, ale nie przez efekt taki jak rozmycie,
/// dlatego szkło rysuje je samo. Działa tylko wtedy, gdy ktoś go używa (<see cref="Watch"/>).
/// Używać z wątku UI.
/// </summary>
public sealed class DesktopIconsService : IDisposable
{
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectNameChange = 0x800C;
    private const uint WinEventOutOfContext = 0x0000;

    /// <summary>Zmiany przychodzą seriami, np. przy zaznaczaniu wielu ikon naraz.</summary>
    private static readonly TimeSpan ChangeDelay = TimeSpan.FromMilliseconds(120);

    /// <summary>Doczytane miniatury plików system pokazuje bez powiadomienia.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    private readonly MonitorService _monitorService;
    private readonly Logger _logger;
    private readonly DispatcherTimer _timer = new() { Interval = PollInterval };

    // Pole chroni delegata przed usunięciem przez GC, dopóki system trzyma jego adres.
    private readonly WinEventProc _callback;
    private IntPtr _hook;
    private IntPtr _hookedList;
    private IconLayer? _layer;
    private int _watcherCount;
    private bool _isRefreshing;
    private bool _refreshAgain;
    private bool _hasFailed;

    public DesktopIconsService(MonitorService monitorService, Logger logger)
    {
        _monitorService = monitorService;
        _logger = logger;
        _callback = (_, _, window, _, _, _, _) =>
        {
            if (window == _hookedList)
                ScheduleRefresh();
        };
        _timer.Tick += (_, _) => Refresh();
        _monitorService.LayoutRefreshed += OnLayoutRefreshed;
    }

    /// <summary>Ikony są gotowe albo się zmieniły.</summary>
    public event EventHandler? Changed;

    /// <summary>Ekrany, na których są ikony.</summary>
    public IReadOnlyList<MonitorIcons> Current { get; private set; } = [];

    public MonitorIcons? Find(string monitorId) => Current.FirstOrDefault(icons => icons.MonitorId == monitorId);

    /// <summary>Utrzymuje aktualny obraz ikon do czasu zwolnienia zwróconego obiektu.</summary>
    public IDisposable Watch()
    {
        if (_watcherCount++ == 0)
        {
            _timer.Start();
            Refresh();
        }

        return new Watcher(this);
    }

    public void Dispose()
    {
        _watcherCount = 0;
        _monitorService.LayoutRefreshed -= OnLayoutRefreshed;
        Stop();
    }

    private void OnLayoutRefreshed(object? sender, EventArgs e)
    {
        if (_watcherCount > 0)
            ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (_timer.Interval == ChangeDelay)
            return;
        _timer.Stop();
        _timer.Interval = ChangeDelay;
        _timer.Start();
    }

    private async void Refresh()
    {
        _timer.Stop();
        if (_isRefreshing)
        {
            _refreshAgain = true;
            return;
        }

        _isRefreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                var list = DesktopWindow.FindIconList();
                Listen(list);
                var monitors = _monitorService.Current.Monitors;
                var previous = _layer;
                // W tle, bo rysuje wątek Eksploratora, a on bywa zajęty.
                var layer = await Task.Run(() => list == IntPtr.Zero ? null : IconLayer.Capture(list));
                if (_watcherCount == 0)
                    return;
                _hasFailed = false;
                if (previous is null ? layer is null : previous.IsSameAs(layer))
                    continue;

                var images = await Task.Run(() => layer?.Split(monitors) ?? []);
                if (_watcherCount == 0)
                    return;
                _layer = layer;
                Current = images;
                Changed?.Invoke(this, EventArgs.Empty);
            }
            while (_refreshAgain);
        }
        catch (Exception ex)
        {
            // Sprawdzamy regularnie, więc trwały kłopot zapisujemy w logu tylko raz.
            if (!_hasFailed)
                _logger.Warning("Nie udało się odczytać ikon pulpitu; szkło pokaże samą tapetę.", ex);
            _hasFailed = true;
        }
        finally
        {
            _isRefreshing = false;
            if (_watcherCount > 0)
            {
                _timer.Interval = PollInterval;
                _timer.Start();
            }
        }
    }

    /// <summary>Po ponownym uruchomieniu Eksploratora lista jest nowym oknem.</summary>
    private void Listen(IntPtr list)
    {
        if (list == _hookedList)
            return;
        StopListening();
        if (list == IntPtr.Zero)
            return;
        var thread = User32.GetWindowThreadProcessId(list, out var process);
        _hook = SetWinEventHook(EventObjectCreate, EventObjectNameChange, IntPtr.Zero, _callback, process, thread, WinEventOutOfContext);
        _hookedList = list;
    }

    private void StopListening()
    {
        if (_hook != IntPtr.Zero)
            UnhookWinEvent(_hook);
        _hook = _hookedList = IntPtr.Zero;
    }

    private void Stop()
    {
        _timer.Stop();
        _timer.Interval = PollInterval;
        StopListening();
        _layer = null;
        Current = [];
    }

    private void StopWatching()
    {
        if (--_watcherCount == 0)
            Stop();
    }

    private delegate void WinEventProc(
        IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint threadId, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    private sealed class Watcher(DesktopIconsService service) : IDisposable
    {
        private DesktopIconsService? _service = service;

        public void Dispose()
        {
            _service?.StopWatching();
            _service = null;
        }
    }

    /// <summary>Piksele całej listy ikon, z przezroczystością wymnożoną przez kolor.</summary>
    private sealed class IconLayer(PixelRect bounds, byte[] pixels)
    {
        /// <returns>Null, gdy nie da się oddzielić ikon od tła.</returns>
        public static IconLayer? Capture(IntPtr list)
        {
            if (!User32.GetWindowRect(list, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                return null;
            var bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
            var pixels = Gdi32.Draw(bounds.Width, bounds.Height, dc =>
            {
                if (!User32.PrintWindow(list, dc, 0))
                    throw new Win32Exception();
            });

            // Tło bez przezroczystości zasłoniłoby tapetę; lepiej wtedy nie pokazywać ikon wcale.
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] == 0)
                    return new IconLayer(bounds, pixels);
            }

            return null;
        }

        public bool IsSameAs(IconLayer? other) =>
            other is not null && other.Bounds == Bounds && Pixels.AsSpan().SequenceEqual(other.Pixels);

        /// <summary>Wycina obrazy ekranów; ekran bez ikon nie zajmuje pamięci.</summary>
        public IReadOnlyList<MonitorIcons> Split(IReadOnlyList<MonitorSnapshot> monitors)
        {
            var result = new List<MonitorIcons>();
            foreach (var monitor in monitors)
            {
                var area = monitor.BoundsPx;
                var stride = area.Width * 4;
                var part = new byte[stride * area.Height];
                var left = Math.Max(area.Left, Bounds.Left);
                var length = (Math.Min(area.Right, Bounds.Right) - left) * 4;
                for (var y = Math.Max(area.Top, Bounds.Top); length > 0 && y < Math.Min(area.Bottom, Bounds.Bottom); y++)
                {
                    Buffer.BlockCopy(Pixels, ((y - Bounds.Top) * Bounds.Width + left - Bounds.Left) * 4,
                        part, (y - area.Top) * stride + (left - area.Left) * 4, length);
                }

                if (!part.AsSpan().ContainsAnyExcept((byte)0))
                    continue;
                var image = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Pbgra32, null, part, stride);
                image.Freeze();
                result.Add(new MonitorIcons(monitor.MonitorId, area, image));
            }

            return result;
        }

        private PixelRect Bounds { get; } = bounds;
        private byte[] Pixels { get; } = pixels;
    }
}
