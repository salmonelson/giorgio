using System.Windows;
using System.Windows.Threading;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;
using Giorgio.Views;

namespace Giorgio;

/// <summary>Composition root: tworzy usługi, łączy je ze sobą i odpowiada za cykl życia aplikacji.</summary>
public partial class App : Application
{
    private static readonly TimeSpan ErrorNotificationInterval = TimeSpan.FromSeconds(30);

    private readonly AppPaths _paths = AppPaths.ForCurrentUser();
    private readonly Logger _logger;
    private readonly ConfigStore _configStore;
    private readonly AssetStorageService _assets;
    private readonly StartupService _startup = new();
    private readonly Dictionary<Guid, WidgetEditorWindow> _editors = [];

    private SingleInstanceService? _singleInstance;
    private MonitorService? _monitorService;
    private ProfileService? _profiles;
    private RenderWorker? _renderWorker;
    private WallpaperService? _wallpapers;
    private DesktopIconsService? _desktopIcons;
    private WidgetServices? _widgetServices;
    private DesktopGridService? _desktopGrid;
    private WidgetManagerService? _widgetManager;
    private ColorPaletteViewModel? _colorPalette;
    private GoogleSyncService? _googleSync;
    private GoogleCalendarViewModel? _googleCalendar;
    private TrayIconService? _trayIcon;
    private LayoutManagerWindow? _layoutManagerWindow;
    private DateTime _lastErrorNotificationUtc = DateTime.MinValue;

    public App()
    {
        _logger = new Logger(_paths.LogFile);
        _configStore = new ConfigStore(_paths, _logger);
        _assets = new AssetStorageService(_paths, _logger);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Start(isBackgroundStart: e.Args.Contains(StartupService.BackgroundArgument));
        }
        catch (Exception ex)
        {
            // Bez działających usług nie ma czego podtrzymywać, ale użytkownik musi poznać powód.
            _logger.Error("Uruchomienie aplikacji nie powiodło się.", ex);
            MessageBox.Show(
                $"Nie udało się uruchomić aplikacji.\n\n{ex.Message}\n\nSzczegóły: {_logger.LogFile}",
                "Giorgio", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _googleSync?.Dispose();
        _trayIcon?.Dispose();
        _widgetManager?.Dispose();
        _desktopGrid?.Dispose();
        _desktopIcons?.Dispose();
        _wallpapers?.Dispose();
        _renderWorker?.Dispose();
        _profiles?.Dispose();
        _monitorService?.Dispose();
        if (_singleInstance is not null)
        {
            _singleInstance.Dispose();
            _logger.Info("Zamknięto aplikację.");
        }

        base.OnExit(e);
    }

    private void Start(bool isBackgroundStart)
    {
        _singleInstance = SingleInstanceService.TryAcquire(_paths.InstanceKey);
        if (_singleInstance is null)
        {
            Shutdown();
            return;
        }

        _logger.Info($"Uruchomiono aplikację (wersja {GetType().Assembly.GetName().Version}).");
        var loadResult = _configStore.Load();

        var calendar = new CalendarStore(_paths, _logger);
        calendar.Load();
        _googleSync = new GoogleSyncService(calendar, _paths, _logger);
        _googleCalendar = new GoogleCalendarViewModel(_googleSync);

        _monitorService = new MonitorService(_logger);
        // Kolejność ma znaczenie: po zmianie ekranów najpierw wybieramy profil, a dopiero potem rozmieszczamy widgety.
        _profiles = new ProfileService(_configStore, _monitorService, _logger);
        var imageLoader = new ImageLoaderService();
        _renderWorker = new RenderWorker();
        _wallpapers = new WallpaperService(_monitorService, imageLoader, _renderWorker, _logger);
        _desktopIcons = new DesktopIconsService(_monitorService, _logger);
        _widgetServices = new WidgetServices(
            new SvgShapeService(), imageLoader, _assets, _renderWorker, _wallpapers, _desktopIcons,
            new MediaControlService(imageLoader, _logger), new ClickActionService(_logger), calendar, _logger);
        _desktopGrid = new DesktopGridService(_configStore, _monitorService, _logger);
        _widgetManager = new WidgetManagerService(_configStore, _monitorService, _profiles, _desktopGrid, _widgetServices);
        _colorPalette = new ColorPaletteViewModel(_configStore, _wallpapers, _widgetManager, _renderWorker, _logger);
        _widgetManager.Removed += (_, widgetId) => _editors.GetValueOrDefault(widgetId)?.Close();
        _widgetManager.ActionFailed += (_, message) =>
            MessageBox.Show(message, "Giorgio", MessageBoxButton.OK, MessageBoxImage.Warning);

        _trayIcon = new TrayIconService(
            Dispatcher, () => _configStore.Current.IsLayoutUnlocked, () => _widgetManager.AreAllHidden);
        _trayIcon.OpenLayoutManagerRequested += ShowLayoutManager;
        _trayIcon.NewWidgetRequested += () => OpenEditor(null);
        _trayIcon.ToggleLockRequested += ToggleLayoutLock;
        _trayIcon.RefreshMonitorsRequested += _monitorService.RefreshNow;
        _trayIcon.ToggleVisibilityRequested += () => _widgetManager.SetAllHidden(!_widgetManager.AreAllHidden);
        _trayIcon.ExitRequested += ExitApplication;
        _configStore.SaveFailed += (_, ex) =>
            _trayIcon.ShowWarning($"Nie udało się zapisać konfiguracji: {ex.Message}");

        _googleSync.SignInLost += (_, _) =>
            _trayIcon.ShowWarning("Kalendarz Google wymaga ponownego zalogowania w menedżerze layoutu.");

        if (loadResult.WasReset)
            ShowConfigResetMessage(loadResult);

        _widgetManager.Start();
        _googleSync.Start();
        _desktopGrid.Refresh();
#if !DEBUG
        // Wersja robocza i osobny katalog danych nie mają zastępować właściwego programu w menu Start.
        if (_paths.InstanceKey.Length == 0)
            new StartMenuService(_configStore, _logger).EnsureShortcut();
#endif
        _singleInstance.ListenForActivation(() => Dispatcher.BeginInvoke(ShowLayoutManager));

        // Bez widgetów jedynym śladem uruchomienia byłaby ikona w zasobniku, a nowy layout warto od razu móc zmienić.
        if (!isBackgroundStart && (loadResult.IsDemo || _profiles.Active.Widgets.Count == 0))
            ShowLayoutManager();
        if (loadResult.IsDemo)
            _ = ImportBundledLayoutsAsync(_profiles, _monitorService);
    }

    /// <summary>Przy pierwszym uruchomieniu wczytuje layouty położone obok programu, np. wysłane razem z nim.</summary>
    private async Task ImportBundledLayoutsAsync(ProfileService profiles, MonitorService monitors)
    {
        try
        {
            var packages = new LayoutPackageService(_assets);
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(Environment.ProcessPath)!, "*" + LayoutPackageService.Extension))
            {
                var package = await LayoutPackageService.ReadAsync(file);
                if (LayoutManagerViewModel.ConfirmTargets(package, message => MessageBox.Show(
                        message, "Giorgio", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes))
                {
                    profiles.Add(await packages.ImportAsync(file, package, monitors.Current));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Nie udało się wczytać layoutu położonego obok programu.", ex);
            _trayIcon?.ShowWarning("Nie udało się wczytać layoutu położonego obok programu.");
        }
    }

    private void ShowLayoutManager()
    {
        if (_monitorService is null || _widgetManager is null || _profiles is null || _wallpapers is null || _desktopGrid is null || _googleCalendar is null)
            return;

        if (_layoutManagerWindow is null)
        {
            var viewModel = new LayoutManagerViewModel(
                _configStore, _monitorService, _widgetManager, _profiles, _startup, _wallpapers, _googleCalendar,
                new LayoutPackageService(_assets), _logger, OpenEditor);
            var window = new LayoutManagerWindow(viewModel);
            // Siatka na pulpicie ma nadążać za suwakiem, zanim ustawienie zostanie zapisane.
            viewModel.MapChanged += (_, _) => _desktopGrid.Refresh();
            window.StateChanged += (_, _) => _desktopGrid.IsLayoutManagerOpen = window.WindowState != WindowState.Minimized;
            window.Closed += (_, _) =>
            {
                _layoutManagerWindow = null;
                _desktopGrid.IsLayoutManagerOpen = false;
            };
            _layoutManagerWindow = window;
            window.Show();
            _desktopGrid.IsLayoutManagerOpen = true;
        }

        if (_layoutManagerWindow.WindowState == WindowState.Minimized)
            _layoutManagerWindow.WindowState = WindowState.Normal;
        _layoutManagerWindow.Activate();
    }

    /// <param name="widgetId">Null oznacza nowy widget.</param>
    private void OpenEditor(Guid? widgetId)
    {
        if (_widgetManager is null || _profiles is null || _widgetServices is null || _colorPalette is null || _googleCalendar is null)
            return;

        if (widgetId is { } existingId && _editors.TryGetValue(existingId, out var openEditor))
        {
            if (openEditor.WindowState == WindowState.Minimized)
                openEditor.WindowState = WindowState.Normal;
            openEditor.Activate();
            return;
        }

        var existing = _profiles.Active.Widgets.Find(widget => widget.Id == widgetId);
        if (widgetId is not null && existing is null)
            return;

        var widget = existing ?? new WidgetDefinition();
        var editor = new WidgetEditorWindow(new WidgetEditorViewModel(
            widget, isNew: existing is null, _widgetManager, _widgetServices, _colorPalette, _googleCalendar));
        _editors.Add(widget.Id, editor);
        editor.Closed += (_, _) => _editors.Remove(widget.Id);
        editor.Show();
        editor.Activate();
    }

    private void ExitApplication()
    {
        // Edytory zamykamy pierwsze: wycofują swój podgląd, a do tego potrzebują jeszcze okien widgetów.
        foreach (var editor in _editors.Values.ToList())
            editor.Close();
        Shutdown();
    }

    private void ToggleLayoutLock()
    {
        _configStore.Current.IsLayoutUnlocked = !_configStore.Current.IsLayoutUnlocked;
        _configStore.Save();
    }

    private static void ShowConfigResetMessage(ConfigLoadResult result)
    {
        var message = "Plik konfiguracji był uszkodzony lub pochodził z innej wersji aplikacji, " +
                      "więc uruchomiono ją z pustą konfiguracją.\n\n" +
                      $"Poprzedni plik zachowano jako:\n{result.BrokenFile}";
        if (result.PreservedBackupFile is not null)
            message += $"\n\nOstatnia kopia zapasowa:\n{result.PreservedBackupFile}";

        MessageBox.Show(message, "Giorgio", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger.Error("Nieobsłużony wyjątek w wątku UI.", e.Exception);
        e.Handled = true;

        // Błąd powtarzany np. przy każdym rysowaniu nie może zasypać użytkownika powiadomieniami.
        var now = DateTime.UtcNow;
        if (_trayIcon is null || now - _lastErrorNotificationUtc < ErrorNotificationInterval)
            return;
        _lastErrorNotificationUtc = now;
        _trayIcon.ShowWarning($"Wystąpił błąd: {e.Exception.Message}\nSzczegóły zapisano w logu.");
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _logger.Error($"Nieobsłużony wyjątek poza wątkiem UI (kończy proces: {e.IsTerminating}).",
            e.ExceptionObject as Exception);
        if (e.IsTerminating)
        {
            MessageBox.Show(
                $"Aplikacja napotkała krytyczny błąd i zostanie zamknięta.\n\nSzczegóły: {_logger.LogFile}",
                "Giorgio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger.Error("Nieobsłużony wyjątek w zadaniu w tle.", e.Exception);
        e.SetObserved();
    }
}
