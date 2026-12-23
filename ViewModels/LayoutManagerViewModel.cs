using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <param name="Status">Dodatkowa informacja, np. o odłączonym ekranie; pusta, gdy widget jest po prostu widoczny.</param>
public sealed record WidgetListItem(Guid Id, string Name, bool IsOffline, bool IsVisible, bool ScalesWithMonitor, string Status);

public sealed partial class LayoutManagerViewModel : ObservableObject, IDisposable
{
    private readonly ConfigStore _configStore;
    private readonly MonitorService _monitorService;
    private readonly WidgetManagerService _widgetManager;
    private readonly ProfileService _profiles;
    private readonly StartupService _startup;
    private readonly WallpaperService _wallpapers;
    private readonly LayoutPackageService _packages;
    private readonly IDisposable _wallpaperWatch;
    private readonly Logger _logger;
    private readonly Action<Guid?> _openEditor;
    private readonly DispatcherTimer _gridSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <param name="openEditor">Otwiera edytor widgeta o podanym identyfikatorze; null oznacza nowy widget.</param>
    public LayoutManagerViewModel(
        ConfigStore configStore,
        MonitorService monitorService,
        WidgetManagerService widgetManager,
        ProfileService profiles,
        StartupService startup,
        WallpaperService wallpapers,
        GoogleCalendarViewModel googleCalendar,
        LayoutPackageService packages,
        Logger logger,
        Action<Guid?> openEditor)
    {
        _configStore = configStore;
        _monitorService = monitorService;
        _widgetManager = widgetManager;
        _profiles = profiles;
        _startup = startup;
        _wallpapers = wallpapers;
        _packages = packages;
        GoogleCalendar = googleCalendar;
        _logger = logger;
        _openEditor = openEditor;
        Widgets = ReadWidgets();
        Profiles = ReadProfiles();
        _widgetManager.LayoutApplied += OnLayoutApplied;
        _wallpapers.Changed += OnWallpaperChanged;
        _wallpaperWatch = wallpapers.Watch();
        _gridSaveTimer.Tick += (_, _) => SaveGridSize();
    }

    /// <summary>Mapę trzeba narysować od nowa.</summary>
    public event EventHandler? MapChanged;

    /// <summary>Pyta użytkownika o zgodę; okno podstawia tu komunikat.</summary>
    public Func<string, bool> Confirm { get; set; } = _ => true;

    /// <summary>Pokazuje błąd; okno podstawia tu komunikat.</summary>
    public Action<string> ShowError { get; set; } = _ => { };

    public GoogleCalendarViewModel GoogleCalendar { get; }

    // --- Widgety ---

    [ObservableProperty]
    public partial IReadOnlyList<WidgetListItem> Widgets { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(VisibilityButtonText))]
    [NotifyPropertyChangedFor(nameof(ScalesWithMonitor))]
    [NotifyCanExecuteChangedFor(nameof(EditSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleSelectedVisibilityCommand))]
    [NotifyPropertyChangedFor(nameof(IsSelectionOffline))]
    [NotifyCanExecuteChangedFor(nameof(HighlightSelectedCommand))]
    public partial WidgetListItem? SelectedWidget { get; set; }

    public bool HasNoWidgets => Widgets.Count == 0;
    public bool IsSelectionOffline => SelectedWidget?.IsOffline == true;
    public bool HasSelection => SelectedWidget is not null;
    public string VisibilityButtonText => SelectedWidget?.IsVisible == false ? "Pokaż" : "Ukryj";

    public bool ScalesWithMonitor
    {
        get => SelectedWidget?.ScalesWithMonitor == true;
        set
        {
            if (SelectedWidget is { } selected && value != selected.ScalesWithMonitor)
                _widgetManager.SetScaleWithMonitorHeight(selected.Id, value);
        }
    }

    // --- Mapa ---

    public IReadOnlyList<MonitorSnapshot> Monitors => _monitorService.Current.Monitors;

    public IReadOnlyList<WidgetMapItem> MapItems => _widgetManager.GetMapItems();

    public MonitorWallpaper? FindWallpaper(string monitorId) => _wallpapers.Find(monitorId);

    /// <summary>Sprawdza, czy tapeta nie zmieniła się, gdy okno było w tle.</summary>
    public void RefreshWallpapers() => _ = _wallpapers.RefreshAsync();

    public string TopologyText => _monitorService.Current.Topology switch
    {
        DisplayTopology.Extend => "EXTEND – ekrany rozszerzone",
        DisplayTopology.Clone => "CLONE – ekrany zduplikowane",
        DisplayTopology.Internal => "INTERNAL – tylko ekran komputera",
        DisplayTopology.External => "EXTERNAL – tylko drugi ekran",
        _ => "Nieznany tryb ekranów"
    };

    public double MinGridSize => LayoutProfile.MinGridSizeDip;
    public double MaxGridSize => LayoutProfile.MaxGridSizeDip;

    public bool IsGridEnabled
    {
        get => _profiles.Active.IsGridEnabled;
        set
        {
            if (value == IsGridEnabled)
                return;
            _profiles.Active.IsGridEnabled = value;
            _configStore.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Odstęp linii siatki w DIP.</summary>
    public double GridSize
    {
        get => _profiles.Active.GridSizeDip;
        set
        {
            if (value == GridSize)
                return;
            _profiles.Active.GridSizeDip = value;
            OnPropertyChanged();
            MapChanged?.Invoke(this, EventArgs.Empty);

            // Ruch suwaka to seria zmian; do pliku trafia dopiero ostatnia.
            _gridSaveTimer.Stop();
            _gridSaveTimer.Start();
        }
    }

    [ObservableProperty]
    public partial bool IsLiveUpdateEnabled { get; set; } = true;

    // --- Profile ---

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteProfileCommand))]
    public partial IReadOnlyList<Option<Guid>> Profiles { get; private set; }

    public Guid? SelectedProfileId
    {
        get => _profiles.Active.Id;
        set
        {
            // Lista zgłasza null, gdy podmieniamy jej zawartość.
            if (value is { } profileId)
                _profiles.Activate(profileId);
        }
    }

    public string ActiveProfileName => _profiles.Active.Name;

    public bool IsProfileBoundToCurrentMonitors
    {
        get => _profiles.Active.MonitorSignature == _monitorService.Current.Signature;
        set => _profiles.SetActiveBinding(value);
    }

    public string ProfileBindingText
    {
        get
        {
            if (IsProfileBoundToCurrentMonitors)
                return "";
            return _profiles.Active.MonitorSignature is null
                ? "Profil ogólny: używany, gdy żaden inny nie pasuje do podłączonych ekranów."
                : "Profil jest powiązany z innym zestawem ekranów.";
        }
    }

    public bool AutoSwitchProfiles
    {
        get => _configStore.Current.AutoSwitchProfiles;
        set => _profiles.SetAutoSwitch(value);
    }

    // --- Ustawienia ---

    public IReadOnlyList<Option<DisconnectedMonitorBehavior>> DisconnectedBehaviorOptions { get; } =
    [
        new(DisconnectedMonitorBehavior.Hide, "Ukryj"),
        new(DisconnectedMonitorBehavior.MoveToPrimary, "Przenieś na główny")
    ];

    public bool IsLayoutLocked
    {
        get => !_configStore.Current.IsLayoutUnlocked;
        set
        {
            if (value == IsLayoutLocked)
                return;
            _configStore.Current.IsLayoutUnlocked = !value;
            _configStore.Save();
        }
    }

    public DisconnectedMonitorBehavior DisconnectedMonitorBehavior
    {
        get => _configStore.Current.DisconnectedMonitorBehavior;
        set
        {
            if (value == DisconnectedMonitorBehavior)
                return;
            _configStore.Current.DisconnectedMonitorBehavior = value;
            _configStore.Save();
        }
    }

    public bool RunsAtStartup
    {
        get
        {
            try
            {
                return _startup.IsEnabled();
            }
            catch (Exception ex) when (IsRegistryProblem(ex))
            {
                _logger.Warning("Nie można odczytać ustawienia autostartu.", ex);
                return false;
            }
        }
        set
        {
            try
            {
                _startup.SetEnabled(value);
            }
            catch (Exception ex) when (IsRegistryProblem(ex))
            {
                _logger.Error("Nie można zmienić ustawienia autostartu.", ex);
                ShowError($"Nie udało się zmienić uruchamiania z systemem.\n\n{ex.Message}");
            }

            OnPropertyChanged();
        }
    }

    // --- Operacje na mapie ---

    public void SelectWidget(Guid? widgetId) => SelectedWidget = Widgets.FirstOrDefault(widget => widget.Id == widgetId);

    /// <summary>Przesuwa widget po mapie względem zapisanego miejsca, w pikselach fizycznych pulpitu.</summary>
    public PixelRect? DragWidget(Guid widgetId, int deltaX, int deltaY, bool isFinished) =>
        _widgetManager.Move(widgetId, deltaX, deltaY, IsGridEnabled, IsLiveUpdateEnabled, commit: isFinished);

    public void CancelDrag() => _widgetManager.CancelMove();

    public void NudgeSelected(int deltaX, int deltaY)
    {
        if (SelectedWidget is { } selected)
            _widgetManager.Nudge(selected.Id, deltaX, deltaY);
    }

    // --- Profile: operacje wymagające nazwy z okna dialogowego ---

    /// <param name="sourceProfileId">Profil do skopiowania; null oznacza pusty.</param>
    public void CreateProfile(string name, Guid? sourceProfileId) => _profiles.Create(name, sourceProfileId);

    public void RenameProfile(string name) => _profiles.RenameActive(name);

    // --- Pliki z layoutem ---

    /// <summary>Trwa eksport albo import.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTransferLayout))]
    public partial bool IsTransferringLayout { get; private set; }
    public bool CanTransferLayout => !IsTransferringLayout;

    public bool HasNotes => _profiles.Active.Widgets.Exists(widget => widget is { Type: WidgetType.NoteList, Notes.Count: > 0 });

    /// <summary>Liczba i łączny rozmiar obrazków z pokazów slajdów.</summary>
    public async Task<(int Count, long Bytes)> MeasureSlidesAsync()
    {
        var folders = LayoutPackageService.GetSlideFolders(_profiles.Active);
        var slides = await Task.Run(() => LayoutPackageService.FindSlides(folders));
        return (slides.Count, slides.Sum(slide => slide.Length));
    }

    public Task ExportLayoutAsync(string file, LayoutExportOptions options) => TransferAsync("Nie udało się zapisać pliku z layoutem.",
        () => _packages.ExportAsync(_profiles.Active, _monitorService.Current, options, file));

    public Task ImportLayoutAsync(string file) => TransferAsync("Nie udało się wczytać pliku z layoutem.", async () =>
    {
        var package = await LayoutPackageService.ReadAsync(file);
        if (!ConfirmTargets(package, Confirm))
            return;
        _profiles.Add(await _packages.ImportAsync(file, package, _monitorService.Current));
    });

    /// <summary>Layout od innej osoby może mieć skróty do dowolnych programów, więc użytkownik ma je najpierw zobaczyć.</summary>
    public static bool ConfirmTargets(LayoutPackage package, Func<string, bool> confirm)
    {
        const int maxShown = 12;
        const int maxLength = 100;
        var targets = LayoutPackageService.GetLaunchTargets(package);
        if (targets.Count == 0)
            return true;
        var lines = targets.Take(maxShown).Select(target => "• " + (target.Length > maxLength ? target[..maxLength] + "…" : target).ReplaceLineEndings(" "));
        var rest = targets.Count > maxShown ? $"\n…i jeszcze {targets.Count - maxShown}" : "";
        return confirm($"Widgety z layoutu „{package.Layout.Name}” otwierają po kliknięciu:\n\n{string.Join('\n', lines)}{rest}\n\nZaimportować ten layout?");
    }

    private async Task TransferAsync(string failure, Func<Task> action)
    {
        if (IsTransferringLayout)
            return;
        IsTransferringLayout = true;
        try
        {
            await action();
        }
        catch (LayoutPackageException ex)
        {
            _logger.Warning(failure, ex);
            ShowError(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.Error(failure, ex);
            ShowError($"{failure}\n\n{ex.Message}");
        }
        finally
        {
            IsTransferringLayout = false;
        }
    }

    public void Dispose()
    {
        _widgetManager.LayoutApplied -= OnLayoutApplied;
        _wallpapers.Changed -= OnWallpaperChanged;
        _wallpaperWatch.Dispose();
        if (_gridSaveTimer.IsEnabled)
            SaveGridSize();
    }

    private void SaveGridSize()
    {
        _gridSaveTimer.Stop();
        _configStore.Save();
    }

    [RelayCommand]
    private void AddWidget() => _openEditor(null);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditSelected()
    {
        if (SelectedWidget is { } selected)
            _openEditor(selected.Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DuplicateSelected()
    {
        if (SelectedWidget is { } selected && _widgetManager.Duplicate(selected.Id) is { } copyId)
            SelectWidget(copyId);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RemoveSelected()
    {
        if (SelectedWidget is { } selected && Confirm($"Usunąć widget „{selected.Name}”?"))
            _widgetManager.Remove(selected.Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ToggleSelectedVisibility()
    {
        if (SelectedWidget is { } selected)
            _widgetManager.SetVisible(selected.Id, !selected.IsVisible);
    }

    [RelayCommand]
    private void ReassignSelected()
    {
        if (SelectedWidget is { IsOffline: true } selected)
            _widgetManager.ReassignToPrimary(selected.Id);
    }

    [RelayCommand(CanExecute = nameof(CanHighlight))]
    private void HighlightSelected()
    {
        if (SelectedWidget is { } selected)
            _widgetManager.Highlight(selected.Id);
    }

    private bool CanHighlight() => SelectedWidget is { IsVisible: true };

    [RelayCommand(CanExecute = nameof(CanDeleteProfile))]
    private void DeleteProfile()
    {
        var widgets = Widgets.Count == 0 ? "" : $" razem z jego widgetami ({Widgets.Count})";
        if (Confirm($"Usunąć profil „{ActiveProfileName}”{widgets}?"))
            _widgetManager.RemoveActiveProfile();
    }

    private bool CanDeleteProfile() => Profiles.Count > 1;

    private IReadOnlyList<Option<Guid>> ReadProfiles() =>
        [.. _profiles.All.Select(profile => new Option<Guid>(profile.Id, profile.Name))];

    private IReadOnlyList<WidgetListItem> ReadWidgets() => [.. _profiles.Active.Widgets.Select(widget =>
    {
        var placement = _widgetManager.FindPlacement(widget.Id);
        var isOffline = _widgetManager.IsOffline(widget.Id);
        var isVisible = placement?.IsVisible ?? true;
        var status = string.Join(", ", new[]
        {
            isOffline ? $"Offline: {GetMonitorName(placement?.MonitorId)}" : null,
            isVisible ? null : "ukryty"
        }.OfType<string>());
        return new WidgetListItem(
            widget.Id, widget.Name, isOffline, isVisible, placement?.ScaleWithMonitorHeight ?? false, status);
    })];

    private string GetMonitorName(string? monitorId) =>
        _profiles.All.SelectMany(profile => profile.KnownMonitors)
            .FirstOrDefault(monitor => monitor.MonitorId == monitorId)?.FriendlyName ?? "nieznany ekran";

    // Zmiany przychodzą też z menu zasobnika, z pulpitu i po przełączeniu ekranów.
    private void OnLayoutApplied(object? sender, EventArgs e)
    {
        // Podmiana listy kasuje zaznaczenie, więc robimy to tylko przy rzeczywistej zmianie.
        var widgets = ReadWidgets();
        if (!widgets.SequenceEqual(Widgets))
        {
            var selectedId = SelectedWidget?.Id;
            Widgets = widgets;
            SelectWidget(selectedId);
        }

        var profiles = ReadProfiles();
        if (!profiles.SequenceEqual(Profiles))
            Profiles = profiles;

        OnPropertyChanged(nameof(HasNoWidgets));
        OnPropertyChanged(nameof(SelectedProfileId));
        OnPropertyChanged(nameof(IsGridEnabled));
        OnPropertyChanged(nameof(GridSize));
        OnPropertyChanged(nameof(IsProfileBoundToCurrentMonitors));
        OnPropertyChanged(nameof(ProfileBindingText));
        OnPropertyChanged(nameof(AutoSwitchProfiles));
        OnPropertyChanged(nameof(IsLayoutLocked));
        OnPropertyChanged(nameof(DisconnectedMonitorBehavior));
        OnPropertyChanged(nameof(TopologyText));
        MapChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnWallpaperChanged(object? sender, EventArgs e) => MapChanged?.Invoke(this, EventArgs.Empty);

    private static bool IsRegistryProblem(Exception exception) =>
        exception is UnauthorizedAccessException or System.Security.SecurityException or IOException;
}
