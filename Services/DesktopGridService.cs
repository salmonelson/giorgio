using Giorgio.Views;

namespace Giorgio.Services;

/// <summary>
/// Pokazuje siatkę na pulpicie, gdy można przestawiać widgety: pozycje są odblokowane albo otwarty jest
/// menedżer layoutu. Używać z wątku UI.
/// </summary>
public sealed class DesktopGridService : IDisposable
{
    private readonly ConfigStore _configStore;
    private readonly MonitorService _monitorService;
    private readonly Logger _logger;
    private readonly Dictionary<string, GridWindow> _windows = [];
    private bool _isLayoutManagerOpen;

    public DesktopGridService(ConfigStore configStore, MonitorService monitorService, Logger logger)
    {
        _configStore = configStore;
        _monitorService = monitorService;
        _logger = logger;
        _configStore.Saved += OnChanged;
        _monitorService.LayoutRefreshed += OnChanged;
    }

    public bool IsLayoutManagerOpen
    {
        get => _isLayoutManagerOpen;
        set
        {
            _isLayoutManagerOpen = value;
            Refresh();
        }
    }

    /// <summary>Dopasowuje siatkę do ustawień i ekranów. Bez zmian niczego nie rysuje.</summary>
    public void Refresh()
    {
        var config = _configStore.Current;
        var isVisible = config.ActiveProfile.IsGridEnabled && (config.IsLayoutUnlocked || IsLayoutManagerOpen);
        var monitors = isVisible ? _monitorService.Current.Monitors : [];

        // Okna wielkości ekranu zajmują pamięć, więc niepotrzebne zamykamy, a nie ukrywamy.
        foreach (var id in _windows.Keys.Except(monitors.Select(monitor => monitor.MonitorId)).ToList())
        {
            _windows.Remove(id, out var window);
            window!.Close();
        }

        foreach (var monitor in monitors)
        {
            try
            {
                if (!_windows.TryGetValue(monitor.MonitorId, out var window))
                    _windows.Add(monitor.MonitorId, window = new GridWindow());
                window.Show(monitor.WorkingAreaPx, config.ActiveProfile.GridSizeDip * monitor.DpiScale);
            }
            catch (Exception ex)
            {
                // Bez siatki nadal da się ustawiać widgety.
                _logger.Error("Nie udało się pokazać siatki na pulpicie.", ex);
            }
        }
    }

    /// <summary>Utrzymuje siatkę nad ikonami, a pod widgetami.</summary>
    /// <returns>False, gdy była już na miejscu.</returns>
    public bool RestoreZOrder()
    {
        var wasMoved = false;
        foreach (var window in _windows.Values)
            wasMoved |= window.RestoreZOrder();
        return wasMoved;
    }

    public void Dispose()
    {
        _configStore.Saved -= OnChanged;
        _monitorService.LayoutRefreshed -= OnChanged;
        foreach (var window in _windows.Values)
            window.Close();
        _windows.Clear();
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();
}
