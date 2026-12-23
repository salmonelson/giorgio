using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Giorgio.Interop;
using Giorgio.Models;
using Microsoft.Win32;

namespace Giorgio.Services;

/// <summary>Odczytuje układ ekranów i zgłasza jego zmiany po ustaniu serii zdarzeń. Używać z wątku UI.</summary>
public sealed class MonitorService : IDisposable
{
    private const double DefaultDpi = 96.0;
    private const int MaxQueryAttempts = 5;
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(400);

    private readonly Logger _logger;
    private readonly DispatcherTimer _debounceTimer;
    private readonly HwndSource _listener;

    public MonitorService(Logger logger)
    {
        _logger = logger;

        _debounceTimer = new DispatcherTimer { Interval = DebounceDelay };
        _debounceTimer.Tick += (_, _) => RefreshNow();

        // Zwykłe ukryte okno najwyższego poziomu: okna message-only nie dostają rozgłaszanego WM_DISPLAYCHANGE.
        _listener = new HwndSource(new HwndSourceParameters("Giorgio.DisplayListener")
        {
            WindowStyle = User32.WsPopup,
            ExtendedWindowStyle = User32.WsExToolWindow,
            Width = 0,
            Height = 0
        });
        _listener.AddHook(ListenerWndProc);
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        RefreshNow();
    }

    public MonitorLayout Current { get; private set; } = MonitorLayout.Empty;

    /// <summary>
    /// Zgłaszane po każdym odświeżeniu, także gdy układ się nie zmienił:
    /// Windows mógł w tym czasie sam poprzesuwać okna.
    /// </summary>
    public event EventHandler? LayoutRefreshed;

    /// <summary>System zgłosił zmianę tapety.</summary>
    public event EventHandler? WallpaperChanged;

    /// <summary>Planuje odświeżenie 400 ms po ostatnim wywołaniu.</summary>
    public void RequestRefresh()
    {
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    public void RefreshNow()
    {
        _debounceTimer.Stop();

        var layout = ReadLayout();
        if (layout.Monitors.Count == 0)
        {
            // Stan przejściowy w trakcie przełączania ekranów; po nim przyjdzie kolejne zdarzenie.
            _logger.Warning("System nie zgłosił żadnego monitora. Zachowano poprzedni układ.");
            return;
        }

        if (layout.Signature != Current.Signature || !layout.Monitors.SequenceEqual(Current.Monitors))
            _logger.Info($"Układ ekranów: {Describe(layout)}");

        Current = layout;
        LayoutRefreshed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _debounceTimer.Stop();
        _listener.Dispose();
    }

    // SystemEvents może zgłosić zdarzenie z własnego wątku.
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        _debounceTimer.Dispatcher.BeginInvoke(RequestRefresh);

    private IntPtr ListenerWndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message is User32.WmDisplayChange or User32.WmDpiChanged
            || (message == User32.WmSettingChange && wParam == User32.SpiSetWorkArea))
        {
            RequestRefresh();
        }
        else if (message == User32.WmSettingChange && wParam == User32.SpiSetDeskWallpaper)
        {
            WallpaperChanged?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }

    private MonitorLayout ReadLayout()
    {
        var targets = ReadActiveTargets();
        var monitors = new List<MonitorSnapshot>();

        User32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new User32.MonitorInfoEx { Size = Marshal.SizeOf<User32.MonitorInfoEx>() };
            if (User32.GetMonitorInfo(handle, ref info))
                monitors.Add(CreateSnapshot(handle, info, targets));
            return true;
        }, IntPtr.Zero);

        monitors = [.. monitors
            .OrderByDescending(monitor => monitor.IsPrimary)
            .ThenBy(monitor => monitor.BoundsPx.Left)
            .ThenBy(monitor => monitor.BoundsPx.Top)];

        var topology = ReadTopology() ?? InferTopology(targets, monitors.Count);
        var ids = targets.Select(target => target.MonitorId)
            .Concat(monitors.Select(monitor => monitor.MonitorId))
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase);
        var signature = $"{topology.ToString().ToUpperInvariant()}|{string.Join('|', ids)}";

        return new MonitorLayout(monitors, topology, signature);
    }

    private static MonitorSnapshot CreateSnapshot(IntPtr handle, User32.MonitorInfoEx info, List<ActiveTarget> targets)
    {
        // Przy klonowaniu jeden ekran logiczny ma kilka monitorów; pierwszy na liście systemu ma najwyższy priorytet.
        var target = targets.FirstOrDefault(candidate => candidate.GdiDeviceName == info.DeviceName);
        var dpi = Shcore.GetDpiForMonitor(handle, Shcore.MdtEffectiveDpi, out var dpiX, out _) == 0 ? dpiX : DefaultDpi;

        return new MonitorSnapshot
        {
            MonitorId = string.IsNullOrEmpty(target?.MonitorId) ? info.DeviceName : target.MonitorId,
            FriendlyName = string.IsNullOrEmpty(target?.FriendlyName)
                ? info.DeviceName.Replace(@"\\.\", "")
                : target.FriendlyName,
            BoundsPx = ToPixelRect(info.Monitor),
            WorkingAreaPx = ToPixelRect(info.WorkArea),
            IsPrimary = (info.Flags & User32.MonitorInfoPrimary) != 0,
            DpiScale = dpi / DefaultDpi
        };
    }

    private List<ActiveTarget> ReadActiveTargets()
    {
        const uint flags = DisplayConfig.QdcOnlyActivePaths | DisplayConfig.QdcVirtualModeAware;

        // Między pobraniem rozmiarów a zapytaniem układ może się zmienić, stąd ponawianie.
        for (var attempt = 0; attempt < MaxQueryAttempts; attempt++)
        {
            var error = DisplayConfig.GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount);
            if (error == DisplayConfig.ErrorSuccess)
            {
                var paths = new DisplayConfig.PathInfo[pathCount];
                var modes = new DisplayConfig.ModeInfo[modeCount];
                error = DisplayConfig.QueryDisplayConfig(
                    flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (error == DisplayConfig.ErrorSuccess)
                    return [.. paths.Take((int)pathCount).Select(ReadTarget)];
            }

            if (error != DisplayConfig.ErrorInsufficientBuffer)
            {
                _logger.Warning($"QueryDisplayConfig zwróciło błąd {error}. Użyto nazw urządzeń.");
                break;
            }
        }

        return [];
    }

    private static ActiveTarget ReadTarget(DisplayConfig.PathInfo path)
    {
        var source = new DisplayConfig.SourceDeviceName
        {
            Header = new DisplayConfig.DeviceInfoHeader
            {
                Type = DisplayConfig.GetSourceName,
                Size = (uint)Marshal.SizeOf<DisplayConfig.SourceDeviceName>(),
                AdapterId = path.SourceAdapterId,
                Id = path.SourceId
            }
        };
        var target = new DisplayConfig.TargetDeviceName
        {
            Header = new DisplayConfig.DeviceInfoHeader
            {
                Type = DisplayConfig.GetTargetName,
                Size = (uint)Marshal.SizeOf<DisplayConfig.TargetDeviceName>(),
                AdapterId = path.TargetAdapterId,
                Id = path.TargetId
            }
        };

        var hasSource = DisplayConfig.DisplayConfigGetDeviceInfo(ref source) == DisplayConfig.ErrorSuccess;
        var hasTarget = DisplayConfig.DisplayConfigGetDeviceInfo(ref target) == DisplayConfig.ErrorSuccess;
        return new ActiveTarget(
            hasSource ? source.ViewGdiDeviceName : "",
            hasTarget ? target.MonitorDevicePath : "",
            hasTarget ? target.MonitorFriendlyDeviceName : "",
            IsInternalPanel(path.OutputTechnology));
    }

    /// <summary>Topologię podaje tylko zapytanie z QDC_DATABASE_CURRENT, dlatego jest osobne.</summary>
    private static DisplayTopology? ReadTopology()
    {
        const uint flags = DisplayConfig.QdcDatabaseCurrent | DisplayConfig.QdcVirtualModeAware;

        if (DisplayConfig.GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount) != DisplayConfig.ErrorSuccess)
            return null;

        var paths = new DisplayConfig.PathInfo[pathCount];
        var modes = new DisplayConfig.ModeInfo[modeCount];
        var error = DisplayConfig.QueryDisplayConfig(
            flags, ref pathCount, paths, ref modeCount, modes, out uint topologyId);
        if (error != DisplayConfig.ErrorSuccess)
            return null;

        return topologyId switch
        {
            1 => DisplayTopology.Internal,
            2 => DisplayTopology.Clone,
            4 => DisplayTopology.Extend,
            8 => DisplayTopology.External,
            _ => null
        };
    }

    private static DisplayTopology InferTopology(List<ActiveTarget> targets, int monitorCount)
    {
        if (monitorCount > 1)
            return DisplayTopology.Extend;

        return targets.Count switch
        {
            0 => DisplayTopology.Unknown,
            1 => targets[0].IsInternal ? DisplayTopology.Internal : DisplayTopology.External,
            _ => DisplayTopology.Clone
        };
    }

    /// <summary>LVDS, wbudowany DisplayPort, wbudowany UDI oraz ogólne INTERNAL.</summary>
    private static bool IsInternalPanel(uint outputTechnology) => outputTechnology is 6 or 11 or 13 or 0x80000000;

    private static PixelRect ToPixelRect(User32.Rect rect) =>
        new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);

    private static string Describe(MonitorLayout layout) =>
        $"{layout.Topology}; " + string.Join("; ", layout.Monitors.Select(monitor =>
            $"{monitor.FriendlyName}{(monitor.IsPrimary ? " (główny)" : "")} " +
            $"{monitor.BoundsPx.Width}x{monitor.BoundsPx.Height} @ {monitor.BoundsPx.Left},{monitor.BoundsPx.Top} " +
            $"{monitor.DpiScale:P0} [{monitor.MonitorId}]"));

    private sealed record ActiveTarget(string GdiDeviceName, string MonitorId, string FriendlyName, bool IsInternal);
}
