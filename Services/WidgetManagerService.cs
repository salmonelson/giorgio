using System.Windows.Media.Imaging;
using Giorgio.Models;
using Giorgio.ViewModels;
using Giorgio.Views;

namespace Giorgio.Services;

/// <summary>Widget widoczny na mapie ekranów. Prostokąty są w pikselach fizycznych pulpitu.</summary>
/// <param name="VisibleRect">Treść z obramowaniem.</param>
/// <param name="OuterRect">Całe okno, razem z miejscem na cień.</param>
public sealed record WidgetMapItem(
    Guid Id, string Name, PixelRect VisibleRect, PixelRect OuterRect, bool IsVisible, WidgetViewModel ViewModel);

/// <summary>Tworzy okna widgetów i utrzymuje je na właściwych miejscach. Używać z wątku UI.</summary>
public sealed class WidgetManagerService : IDisposable
{
    private const double DuplicateOffset = 0.03;

    private readonly ConfigStore _configStore;
    private readonly MonitorService _monitorService;
    private readonly ProfileService _profiles;
    private readonly WidgetServices _services;
    private readonly DesktopGridService _grid;
    private readonly DesktopOrderWatcher _orderWatcher;
    private readonly Logger _logger;
    private readonly Dictionary<Guid, WidgetHost> _hosts = [];

    /// <summary>
    /// Miejsca na ekranie głównym nadane widgetom z odłączonych monitorów. Celowo tylko w pamięci:
    /// zapisane położenie musi przetrwać do powrotu monitora.
    /// </summary>
    private readonly Dictionary<Guid, WidgetPlacement> _temporaryPlacements = [];

    /// <summary>Widgety pokazywane z niezapisanymi zmianami z edytora.</summary>
    private readonly HashSet<Guid> _previewedIds = [];

    /// <summary>Miejsca nowych widgetów, których jeszcze nie ma w konfiguracji.</summary>
    private readonly Dictionary<Guid, WidgetPlacement> _unsavedPlacements = [];

    private Guid _appliedProfileId;

    public WidgetManagerService(
        ConfigStore configStore,
        MonitorService monitorService,
        ProfileService profiles,
        DesktopGridService grid,
        WidgetServices services)
    {
        _configStore = configStore;
        _monitorService = monitorService;
        _profiles = profiles;
        _grid = grid;
        _services = services;
        _logger = services.Logger;

        _orderWatcher = new DesktopOrderWatcher(_logger, RestoreZOrder);
        _monitorService.LayoutRefreshed += OnLayoutChanged;
        _configStore.Saved += OnLayoutChanged;
    }

    /// <summary>Komunikat o nieudanej akcji kliknięcia.</summary>
    public event EventHandler<string>? ActionFailed;

    /// <summary>Widget został usunięty; argumentem jest jego identyfikator.</summary>
    public event EventHandler<Guid>? Removed;

    /// <summary>Widgety zostały rozmieszczone na nowo po zmianie ekranów, konfiguracji lub położenia.</summary>
    public event EventHandler? LayoutApplied;

    /// <summary>Tymczasowe ukrycie wszystkich widgetów; nie jest zapisywane.</summary>
    public bool AreAllHidden { get; private set; }

    public LayoutProfile ActiveProfile => _profiles.Active;

    public void Start()
    {
        ApplyLayout();
    }

    /// <summary>Zapisuje nowy lub zmieniony widget. Gdy zapis się nie uda, konfiguracja pozostaje bez zmian.</summary>
    public bool Commit(WidgetDefinition widget)
    {
        widget.EnsureContentElement();
        KeepListContent(widget);
        // Edytor mógł zostać otwarty przed przełączeniem profilu; widget pozostaje wtedy w swoim.
        var profile = FindOwner(widget.Id) ?? ActiveProfile;
        var previousWidgets = profile.Widgets.ToList();
        var previousPlacements = profile.Placements.ToList();

        var index = profile.Widgets.FindIndex(existing => existing.Id == widget.Id);
        if (index >= 0)
        {
            profile.Widgets[index] = widget;
        }
        else
        {
            profile.Widgets.Add(widget);
            if (_unsavedPlacements.TryGetValue(widget.Id, out var unsaved))
                profile.Placements.Add(unsaved);
        }

        profile.Placements = profile.Placements.ConvertAll(placement =>
            placement.WidgetId == widget.Id ? WithSizeOf(placement, widget) : placement);

        if (profile == ActiveProfile)
        {
            ShowDefinition(widget);
            GetOrCreatePlacement(widget);
        }

        if (!_configStore.Save())
        {
            profile.Widgets = previousWidgets;
            profile.Placements = previousPlacements;
            _previewedIds.Add(widget.Id);
            return false;
        }

        _previewedIds.Remove(widget.Id);
        _unsavedPlacements.Remove(widget.Id);
        ApplyLayout();
        DeleteUnusedSlides(previousWidgets.Where(previous => previous.Id == widget.Id));
        return true;
    }

    /// <summary>Pokazuje widget z niezapisanymi zmianami, także taki, którego jeszcze nie ma w konfiguracji.</summary>
    public void Preview(WidgetDefinition widget)
    {
        // Widget z innego profilu nie ma teraz czego pokazywać na pulpicie.
        if (FindOwner(widget.Id) is { } owner && owner != ActiveProfile)
            return;

        widget.EnsureContentElement();
        KeepListContent(widget);
        _previewedIds.Add(widget.Id);
        ShowDefinition(widget);
        GetOrCreatePlacement(widget);
        ApplyLayout();
    }

    /// <summary>Przywraca zapisany stan widgeta; niezapisany nowy widget znika z pulpitu.</summary>
    public void EndPreview(Guid widgetId)
    {
        if (!_previewedIds.Remove(widgetId))
            return;

        if (FindWidget(widgetId) is { } saved)
            ShowDefinition(saved);
        else
            CloseWindow(widgetId);
        ApplyLayout();
    }

    /// <summary>Zapomina miejsce nowego widgeta, którego użytkownik nie zapisał.</summary>
    public void ForgetUnsaved(Guid widgetId) => _unsavedPlacements.Remove(widgetId);

    /// <summary>Usuwa widget z aktywnego profilu razem z jego plikami.</summary>
    public void Remove(Guid widgetId)
    {
        if (FindWidget(widgetId) is not { } removed)
            return;

        ActiveProfile.Widgets.Remove(removed);
        ActiveProfile.Placements.RemoveAll(placement => placement.WidgetId == widgetId);
        _temporaryPlacements.Remove(widgetId);
        _previewedIds.Remove(widgetId);
        CloseWindow(widgetId);

        // Pliki kasujemy dopiero po zapisie: nieudany zapis oznacza, że widget wróci po restarcie.
        if (!_configStore.Save())
            return;
        Removed?.Invoke(this, widgetId);
        DeleteUnusedAssets([removed.Shape.SvgFileName], removed.ImageFileNames);
        DeleteUnusedSlides([removed]);
    }

    /// <summary>Usuwa aktywny profil, jego widgety i pliki, których nie używa żaden inny profil.</summary>
    public void RemoveActiveProfile()
    {
        if (_profiles.DeleteActive() is not { } removed)
            return;
        foreach (var widget in removed.Widgets)
            Removed?.Invoke(this, widget.Id);
        DeleteUnusedAssets(
            removed.Widgets.Select(widget => widget.Shape.SvgFileName),
            removed.Widgets.SelectMany(widget => widget.ImageFileNames));
        DeleteUnusedSlides(removed.Widgets);
    }

    /// <summary>Usuwa zaimportowane pokazy slajdów, których używały tylko podane widgety.</summary>
    private void DeleteUnusedSlides(IEnumerable<WidgetDefinition> formerWidgets)
    {
        var used = _configStore.Current.AllWidgets.SelectMany(widget => widget.Elements).Select(element => element.Folder)
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in formerWidgets.SelectMany(widget => widget.Elements).Select(element => element.Folder).OfType<string>().ToList())
        {
            if (!used.Contains(folder))
                _services.Assets.DeleteSlides(folder);
        }
    }

    /// <summary>Tworzy kopię widgeta obok oryginału.</summary>
    /// <returns>Identyfikator kopii albo null, gdy oryginału już nie ma.</returns>
    public Guid? Duplicate(Guid widgetId)
    {
        if (FindWidget(widgetId) is not { } source)
            return null;

        // Kopia korzysta z tych samych plików; usuwamy je dopiero, gdy nie używa ich żaden widget.
        var copy = source.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = $"{source.Name} (kopia)";
        ActiveProfile.Widgets.Add(copy);
        if (FindPlacement(widgetId)?.Clone() is { } placement)
        {
            placement.WidgetId = copy.Id;
            placement.AnchorLeft += placement.AnchorLeft > 0.8 ? -DuplicateOffset : DuplicateOffset;
            placement.AnchorTop += placement.AnchorTop > 0.8 ? -DuplicateOffset : DuplicateOffset;
            ActiveProfile.Placements.Add(placement);
        }

        _configStore.Save();
        return copy.Id;
    }

    /// <summary>Usuwa z podanych plików te, których nie używa żaden zapisany widget.</summary>
    public void DeleteUnusedAssets(IEnumerable<string?> shapeFiles, IEnumerable<string?> imageFiles)
    {
        var widgets = _configStore.Current.AllWidgets.ToList();
        foreach (var file in shapeFiles.Where(file => widgets.All(widget => widget.Shape.SvgFileName != file)))
            _services.Assets.DeleteShape(file);
        foreach (var file in imageFiles.Where(file => widgets.All(widget => !widget.ImageFileNames.Contains(file))))
            _services.Assets.DeleteImage(file);
    }

    public void SetAllHidden(bool hidden)
    {
        AreAllHidden = hidden;
        ApplyLayout();
    }

    /// <summary>Położenie zapisanego widgeta w aktywnym profilu, tylko do odczytu.</summary>
    public WidgetPlacement? FindPlacement(Guid widgetId) =>
        ActiveProfile.Placements.Find(placement => placement.WidgetId == widgetId);

    /// <summary>Czy monitor przypisany widgetowi jest teraz odłączony.</summary>
    public bool IsOffline(Guid widgetId) =>
        FindPlacement(widgetId) is { } placement && Resolve(placement).IsOffline;

    public void SetVisible(Guid widgetId, bool visible) =>
        EditPlacement(widgetId, placement => placement.IsVisible = visible);

    /// <summary>Włącza skalowanie z wysokością ekranu; obecny rozmiar staje się punktem odniesienia.</summary>
    public void SetScaleWithMonitorHeight(Guid widgetId, bool enabled) => EditPlacement(widgetId, placement =>
    {
        placement.ScaleWithMonitorHeight = enabled;
        placement.ReferenceWorkingAreaHeightDip =
            GetWorkingAreaHeightDip(Resolve(placement).Monitor) ?? placement.ReferenceWorkingAreaHeightDip;
    });

    /// <summary>Na stałe przypisuje widget z odłączonego ekranu do głównego, w tym samym miejscu względem krawędzi.</summary>
    public void ReassignToPrimary(Guid widgetId)
    {
        if (_monitorService.Current.Primary is not { } primary)
            return;
        EditPlacement(widgetId, placement =>
        {
            placement.MonitorId = primary.MonitorId;
            placement.FallbackMonitorIndex = 0;
        });
    }

    /// <summary>Gdzie na pulpicie jest (albo pojawi się) widget; null, gdy nie ma podłączonego ekranu.</summary>
    public DesktopLocation? GetDesktopLocation(WidgetDefinition widget)
    {
        if (_hosts.TryGetValue(widget.Id, out var host) && Locate(host) is { } location)
            return CreateLocation(widget, location.Monitor, location.Content);
        return _monitorService.Current.Primary is { } primary
            ? new DesktopLocation(
                primary.MonitorId,
                primary.WorkingAreaPx.CenterX - widget.WidthDip * primary.DpiScale / 2,
                primary.WorkingAreaPx.CenterY - widget.HeightDip * primary.DpiScale / 2, primary.DpiScale)
            : null;
    }

    /// <summary>Obrazki widoczne w widgetach aktywnego profilu.</summary>
    public IReadOnlyList<BitmapSource> GetImages() =>
        [.. _hosts.Values.SelectMany(host => host.ViewModel.Elements.Select(host.ViewModel.GetImage)
                .Append((host.ViewModel.Content as MediaPlayerContentViewModel)?.Cover))
            .OfType<BitmapSource>().Distinct()];

    /// <summary>Zapisane widgety, które mają teraz miejsce na którymś z ekranów.</summary>
    public IReadOnlyList<WidgetMapItem> GetMapItems()
    {
        var items = new List<WidgetMapItem>();
        foreach (var widget in ActiveProfile.Widgets)
        {
            if (!_hosts.TryGetValue(widget.Id, out var host) || Locate(host) is not { } location)
                continue;
            items.Add(new WidgetMapItem(widget.Id, widget.Name, location.VisibleRect, location.OuterRect,
                GetOrCreatePlacement(widget).IsVisible, host.ViewModel));
        }

        return items;
    }

    /// <summary>Przesuwa widget względem zapisanego miejsca, w pikselach fizycznych pulpitu.</summary>
    /// <param name="snap">Ustawia lewy górny róg widgeta na przecięciu linii siatki.</param>
    /// <param name="showOnDesktop">Przesuwa też okno na pulpicie, gdy zmiana nie jest jeszcze zapisywana.</param>
    /// <param name="commit">Zapisuje położenie; bez tego jest to tylko podgląd.</param>
    /// <returns>Końcowy prostokąt okna albo null, gdy widgeta nie można przesunąć.</returns>
    public PixelRect? Move(Guid widgetId, int deltaX, int deltaY, bool snap, bool showOnDesktop, bool commit)
    {
        if (!_hosts.TryGetValue(widgetId, out var host) || Locate(host) is not { } start)
            return null;

        var widget = host.ViewModel.Definition;
        var target = start.VisibleRect with { Left = start.VisibleRect.Left + deltaX, Top = start.VisibleRect.Top + deltaY };
        // O ekranie decyduje środek: widget wystający trochę poza krawędź nie przeskakuje od razu na sąsiedni.
        if (PlacementCalculator.FindMonitor(target.CenterX, target.CenterY, _monitorService.Current) is not { } monitor)
            return null;

        var settled = Settle(widget, target.Left, target.Top, monitor);
        if (snap)
        {
            var corner = SnapCalculator.Snap(
                settled.VisibleRect with { Left = target.Left, Top = target.Top }, monitor.WorkingAreaPx,
                _configStore.Current.ActiveProfile.GridSizeDip * monitor.DpiScale);
            settled = Settle(widget, corner.Left, corner.Top, monitor);
        }

        var outer = WidgetMetrics.AddOutset(settled.Content, widget, monitor.DpiScale);
        host.ViewModel.IsBeingMoved = !commit;
        host.ViewModel.Location = CreateLocation(widget, monitor, settled.Content);
        if (commit)
            StorePlacement(widget, settled.Placement);
        else if (showOnDesktop && host.Window.IsVisible)
            host.Window.ShowAt(outer);
        return outer;
    }

    /// <summary>Przesuwa widget o podaną liczbę pikseli i zapisuje położenie.</summary>
    public void Nudge(Guid widgetId, int deltaX, int deltaY) =>
        Move(widgetId, deltaX, deltaY, snap: false, showOnDesktop: true, commit: true);

    /// <summary>Odstawia okna na zapisane miejsca, np. po przerwanym przeciąganiu.</summary>
    public void CancelMove()
    {
        foreach (var host in _hosts.Values)
            host.ViewModel.IsBeingMoved = false;
        ApplyLayout();
    }

    /// <summary>Na chwilę pokazuje nad wszystkimi oknami ramkę w miejscu widgeta.</summary>
    public void Highlight(Guid widgetId)
    {
        if (_hosts.TryGetValue(widgetId, out var host) && Locate(host) is { } location)
            HighlightWindow.Flash(location.VisibleRect);
    }

    public void Dispose()
    {
        _orderWatcher.Dispose();
        _monitorService.LayoutRefreshed -= OnLayoutChanged;
        _configStore.Saved -= OnLayoutChanged;
        foreach (var widgetId in _hosts.Keys.ToList())
            CloseWindow(widgetId);
    }

    private WidgetDefinition? FindWidget(Guid widgetId) =>
        ActiveProfile.Widgets.Find(widget => widget.Id == widgetId);

    /// <returns>Profil, w którym widget jest zapisany; null dla nowego widgeta.</returns>
    private LayoutProfile? FindOwner(Guid widgetId) =>
        _profiles.All.FirstOrDefault(profile => profile.Widgets.Exists(widget => widget.Id == widgetId));

    private void OnLayoutChanged(object? sender, EventArgs e) => ApplyLayout();

    /// <returns>False, gdy wszystkie okna były już na miejscu.</returns>
    private bool RestoreZOrder()
    {
        var wasMoved = false;
        foreach (var host in _hosts.Values.Where(host => host.Window.IsVisible))
            wasMoved |= host.Window.RestoreZOrder();
        // Siatka na końcu, bo podniesiony widget musi wylądować nad nią.
        return _grid.RestoreZOrder() || wasMoved;
    }

    private void ApplyLayout()
    {
        if (_appliedProfileId != ActiveProfile.Id)
        {
            _appliedProfileId = ActiveProfile.Id;
            _temporaryPlacements.Clear();
        }

        SyncWindows();

        foreach (var (widgetId, host) in _hosts)
        {
            // Przesuwany widget trafi na miejsce po upuszczeniu.
            if (host.Window.IsBeingMoved)
                continue;

            try
            {
                ApplyLayout(widgetId, host);
            }
            catch (Exception ex)
            {
                // Kłopot z jednym widgetem nie może zatrzymać rozmieszczania pozostałych.
                _logger.Error($"Nie udało się umieścić widgeta „{host.ViewModel.Definition.Name}”.", ex);
            }
        }

        LayoutApplied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Dopasowuje okna do widgetów aktywnego profilu; zostawia też podgląd niezapisanych.</summary>
    private void SyncWindows()
    {
        foreach (var widgetId in _hosts.Keys.Where(id => FindWidget(id) is null && !_unsavedPlacements.ContainsKey(id)).ToList())
        {
            _previewedIds.Remove(widgetId);
            CloseWindow(widgetId);
        }

        foreach (var widget in ActiveProfile.Widgets.Where(widget => !_hosts.ContainsKey(widget.Id)))
            OpenWindow(widget);
    }

    private void ApplyLayout(Guid widgetId, WidgetHost host)
    {
        var placement = GetOrCreatePlacement(host.ViewModel.Definition);
        if (!Resolve(placement).IsOffline)
            _temporaryPlacements.Remove(widgetId);

        if (AreAllHidden || !placement.IsVisible || Locate(host) is not { } location)
        {
            host.Window.Hide();
            return;
        }

        host.ViewModel.Location = CreateLocation(host.ViewModel.Definition, location.Monitor, location.Content);
        host.Window.ShowAt(location.OuterRect);
    }

    /// <summary>Oblicza, gdzie widget powinien być teraz widoczny.</summary>
    /// <returns>Null, gdy jego monitor jest odłączony, a ustawienia każą go ukryć.</returns>
    private WidgetLocation? Locate(WidgetHost host)
    {
        var widget = host.ViewModel.Definition;
        var placement = GetOrCreatePlacement(widget);
        var target = Resolve(placement);
        if (target.Monitor is not { } monitor)
            return null;

        var content = PlacementCalculator.ComputeRect(
            GetEffectivePlacement(widget, placement, target.IsOffline), monitor, WidgetMetrics.GetBorderDip(widget));
        return new WidgetLocation(
            monitor, content,
            WidgetMetrics.AddBorder(content, widget, monitor.DpiScale),
            WidgetMetrics.AddOutset(content, widget, monitor.DpiScale));
    }

    private static DesktopLocation CreateLocation(WidgetDefinition widget, MonitorSnapshot monitor, PixelRect content) =>
        new(monitor.MonitorId, content.Left, content.Top, content.Width / widget.WidthDip);

    /// <summary>Położenie z uwzględnieniem tymczasowego miejsca i rozmiaru z podglądu.</summary>
    private WidgetPlacement GetEffectivePlacement(WidgetDefinition widget, WidgetPlacement placement, bool isOffline)
    {
        if (isOffline)
            placement = _temporaryPlacements.GetValueOrDefault(widget.Id, placement);
        return _previewedIds.Contains(widget.Id) ? WithSizeOf(placement, widget) : placement;
    }

    /// <summary>Oblicza położenie dla nowego lewego górnego rogu, już po dopasowaniu do krawędzi i DPI docelowego ekranu.</summary>
    private SettledPlacement Settle(WidgetDefinition widget, int left, int top, MonitorSnapshot monitor)
    {
        var layout = _monitorService.Current;
        var current = GetOrCreatePlacement(widget);
        var placement = GetEffectivePlacement(widget, current, Resolve(current).IsOffline).Clone();
        PlacementCalculator.AssignPosition(placement, left, top, monitor, layout);
        var content = PlacementCalculator.ComputeRect(placement, monitor, WidgetMetrics.GetBorderDip(widget));
        var visible = WidgetMetrics.AddBorder(content, widget, monitor.DpiScale);

        // Zapisujemy położenie po przycięciu; inaczej kolejne przesunięcia przy krawędzi byłyby niewidoczne.
        PlacementCalculator.AssignPosition(placement, visible.Left, visible.Top, monitor, layout);
        return new SettledPlacement(placement, content, visible);
    }

    private void StorePlacement(WidgetDefinition widget, WidgetPlacement placement)
    {
        if (Resolve(GetOrCreatePlacement(widget)).IsOffline)
        {
            _temporaryPlacements[widget.Id] = placement;
            ApplyLayout();
        }
        else if (_unsavedPlacements.ContainsKey(widget.Id))
        {
            _unsavedPlacements[widget.Id] = placement;
            ApplyLayout();
        }
        else
        {
            var placements = ActiveProfile.Placements;
            placements[placements.FindIndex(existing => existing.WidgetId == widget.Id)] = placement;
            if (!_configStore.Save())
                ApplyLayout();
        }
    }

    private void EditPlacement(Guid widgetId, Action<WidgetPlacement> edit)
    {
        if (FindWidget(widgetId) is not { } widget)
            return;
        edit(GetOrCreatePlacement(widget));
        _configStore.Save();
    }

    private PlacementTarget Resolve(WidgetPlacement placement) => PlacementCalculator.ResolveTarget(
        placement, _monitorService.Current, _configStore.Current.DisconnectedMonitorBehavior);

    /// <summary>
    /// Nowy widget trafia w pobliże środka ekranu głównego, z przesunięciem, żeby nie zasłonić poprzedniego.
    /// </summary>
    private WidgetPlacement GetOrCreatePlacement(WidgetDefinition widget)
    {
        if (_unsavedPlacements.TryGetValue(widget.Id, out var unsaved))
            return unsaved;
        if (FindPlacement(widget.Id) is { } existing)
            return existing;

        var placements = ActiveProfile.Placements;
        var primary = _monitorService.Current.Primary;
        var offset = placements.Count % 8 * 0.04;
        var created = new WidgetPlacement
        {
            WidgetId = widget.Id,
            MonitorId = primary?.MonitorId,
            AnchorLeft = 0.35 + offset,
            AnchorTop = 0.2 + offset,
            WidthDip = widget.WidthDip,
            HeightDip = widget.HeightDip,
            ReferenceWorkingAreaHeightDip = GetWorkingAreaHeightDip(primary)
        };

        // Niezapisany widget nie może trafić do pliku przy okazji innego zapisu.
        if (FindWidget(widget.Id) is not null)
            placements.Add(created);
        else
            _unsavedPlacements.Add(widget.Id, created);
        return created;
    }

    /// <returns>To samo położenie z rozmiarem z definicji; bez kopiowania, jeśli rozmiar się nie zmienił.</returns>
    private WidgetPlacement WithSizeOf(WidgetPlacement placement, WidgetDefinition widget)
    {
        if (placement.WidthDip == widget.WidthDip && placement.HeightDip == widget.HeightDip)
            return placement;

        var resized = placement.Clone();
        resized.WidthDip = widget.WidthDip;
        resized.HeightDip = widget.HeightDip;
        resized.ReferenceWorkingAreaHeightDip =
            GetWorkingAreaHeightDip(Resolve(placement).Monitor) ?? placement.ReferenceWorkingAreaHeightDip;
        return resized;
    }

    private static double? GetWorkingAreaHeightDip(MonitorSnapshot? monitor) =>
        monitor is null ? null : monitor.WorkingAreaPx.Height / monitor.DpiScale;

    private void ShowDefinition(WidgetDefinition widget)
    {
        if (_hosts.TryGetValue(widget.Id, out var host))
        {
            if (host.ViewModel.IsCutout == (widget.Type == WidgetType.Cutout))
            {
                _ = host.ViewModel.UpdateAsync(widget);
                return;
            }

            // Samodzielny obrazek ma zupełnie inny rodzaj okna.
            CloseWindow(widget.Id);
        }

        OpenWindow(widget);
    }

    private void OpenWindow(WidgetDefinition widget)
    {
        bool IsUnlocked() => _configStore.Current.IsLayoutUnlocked;
        var viewModel = new WidgetViewModel(widget, _services);
        IWidgetWindow window = widget.Type == WidgetType.Cutout
            ? new CutoutWindow(viewModel, _services, IsUnlocked)
            : new WidgetWindow(viewModel, IsUnlocked);
        viewModel.ListEdited += (_, _) => SaveListContent(viewModel.Definition);
        window.Clicked += (_, trigger) => OnClicked(viewModel.Definition, trigger);
        window.Moving += (_, move) => Move(widget.Id, move.DeltaX, move.DeltaY,
            snap: move.CanSnap && _configStore.Current.ActiveProfile.IsGridEnabled, showOnDesktop: true, commit: move.IsFinished);
        window.MoveCancelled += (_, _) => CancelMove();
        window.DpiMessageReceived += (_, _) => _monitorService.RequestRefresh();
        _hosts.Add(widget.Id, new WidgetHost(viewModel, window));
        _ = viewModel.ReloadAsync();
    }

    /// <summary>Zapisuje listę zmienioną na pulpicie. Niezapisany jeszcze widget trafi do pliku razem z edytorem.</summary>
    private void SaveListContent(WidgetDefinition shown)
    {
        if (FindOwner(shown.Id)?.Widgets.Find(widget => widget.Id == shown.Id) is not { } saved)
            return;
        // Podczas podglądu z edytora pulpit pokazuje kopię, a nie zapisany widget.
        if (!ReferenceEquals(saved, shown))
            CopyListContent(shown, saved);
        _configStore.Save();
    }

    /// <summary>Edytor ma listę z chwili otwarcia, a na pulpicie mogła się od tego czasu zmienić.</summary>
    private void KeepListContent(WidgetDefinition edited)
    {
        var current = _hosts.TryGetValue(edited.Id, out var host) ? host.ViewModel.Definition
            : FindOwner(edited.Id)?.Widgets.Find(widget => widget.Id == edited.Id);
        if (current is { Type: WidgetType.NoteList } && edited.Type == WidgetType.NoteList)
            CopyListContent(current, edited);
    }

    private static void CopyListContent(WidgetDefinition source, WidgetDefinition target)
    {
        target.Name = source.Name;
        target.Notes = [.. source.Notes.Select(note => new NoteItem { Text = note.Text, IsDone = note.IsDone })];
    }

    private void CloseWindow(Guid widgetId)
    {
        if (!_hosts.Remove(widgetId, out var host))
            return;
        host.Window.Close();
        host.ViewModel.Dispose();
    }

    private async void OnClicked(WidgetDefinition widget, ClickTrigger trigger)
    {
        try
        {
            if (widget.Action.Trigger != trigger)
                return;
            if (await _services.ClickActions.ExecuteAsync(widget.Action) is { } error)
                ActionFailed?.Invoke(this, error);
        }
        catch (Exception ex)
        {
            _logger.Error($"Kliknięcie widgeta „{widget.Name}” nie zostało obsłużone.", ex);
        }
    }

    private sealed record WidgetHost(WidgetViewModel ViewModel, IWidgetWindow Window);

    private sealed record WidgetLocation(MonitorSnapshot Monitor, PixelRect Content, PixelRect VisibleRect, PixelRect OuterRect);

    private sealed record SettledPlacement(WidgetPlacement Placement, PixelRect Content, PixelRect VisibleRect);
}
