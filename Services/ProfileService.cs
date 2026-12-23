using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Zarządza profilami layoutu i wybiera profil pasujący do podłączonych ekranów. Używać z wątku UI.</summary>
public sealed class ProfileService : IDisposable
{
    private readonly ConfigStore _configStore;
    private readonly MonitorService _monitorService;
    private readonly Logger _logger;
    private string _lastSignature = "";

    public ProfileService(ConfigStore configStore, MonitorService monitorService, Logger logger)
    {
        _configStore = configStore;
        _monitorService = monitorService;
        _logger = logger;
        _monitorService.LayoutRefreshed += OnLayoutRefreshed;
        OnLayoutRefreshed(this, EventArgs.Empty);
    }

    public IReadOnlyList<LayoutProfile> All => _configStore.Current.Profiles;

    public LayoutProfile Active => All.First(profile => profile.Id == _configStore.Current.ActiveProfileId);

    public void Activate(Guid profileId)
    {
        if (profileId == _configStore.Current.ActiveProfileId || All.All(profile => profile.Id != profileId))
            return;

        _configStore.Current.ActiveProfileId = profileId;
        Active.LastUsedUtc = DateTime.UtcNow;
        RememberMonitors();
        _logger.Info($"Aktywny profil layoutu: „{Active.Name}”.");
        _configStore.Save();
    }

    /// <summary>Tworzy i włącza profil dla bieżących ekranów.</summary>
    /// <param name="sourceProfileId">Profil, którego widgety skopiować; null oznacza pusty profil.</param>
    public void Create(string name, Guid? sourceProfileId)
    {
        var profile = new LayoutProfile
        {
            Name = name.Trim(),
            MonitorSignature = _monitorService.Current.Signature
        };
        if (All.FirstOrDefault(existing => existing.Id == sourceProfileId) is { } source)
        {
            profile.CopyWidgetsFrom(source.Widgets, source.Placements);
            (profile.IsGridEnabled, profile.GridSizeDip) = (source.IsGridEnabled, source.GridSizeDip);
        }

        _configStore.Current.Profiles.Add(profile);
        Activate(profile.Id);
    }

    /// <summary>Dodaje i włącza gotowy profil dla bieżących ekranów.</summary>
    public void Add(LayoutProfile profile)
    {
        var name = string.IsNullOrWhiteSpace(profile.Name) ? "Layout" : profile.Name.Trim();
        profile.Name = name;
        for (var number = 2; All.Any(existing => existing.Name == profile.Name); number++)
            profile.Name = $"{name} ({number})";
        profile.MonitorSignature = _monitorService.Current.Signature;
        _configStore.Current.Profiles.Add(profile);
        Activate(profile.Id);
    }

    public void RenameActive(string name)
    {
        Active.Name = name.Trim();
        _configStore.Save();
    }

    /// <summary>Usuwa aktywny profil razem z jego widgetami. Ostatniego profilu nie da się usunąć.</summary>
    /// <returns>Usunięty profil albo null, gdy nic nie usunięto na trwałe.</returns>
    public LayoutProfile? DeleteActive()
    {
        if (All.Count < 2)
            return null;

        var removed = Active;
        _configStore.Current.Profiles.Remove(removed);
        var next = FindMatch(_monitorService.Current.Signature) ?? All[0];
        _configStore.Current.ActiveProfileId = next.Id;
        _logger.Info($"Usunięto profil „{removed.Name}”. Aktywny: „{next.Name}”.");
        return _configStore.Save() ? removed : null;
    }

    /// <param name="bound">True wiąże aktywny profil z bieżącymi ekranami, false czyni go profilem ogólnym.</param>
    public void SetActiveBinding(bool bound)
    {
        Active.MonitorSignature = bound ? _monitorService.Current.Signature : null;
        _configStore.Save();
    }

    public void SetAutoSwitch(bool enabled)
    {
        _configStore.Current.AutoSwitchProfiles = enabled;
        _configStore.Save();
        SelectForCurrentMonitors();
    }

    public void Dispose() => _monitorService.LayoutRefreshed -= OnLayoutRefreshed;

    private void OnLayoutRefreshed(object? sender, EventArgs e)
    {
        // Tylko faktyczna zmiana zestawu ekranów; inaczej cofalibyśmy ręczny wybór przy każdym odświeżeniu.
        if (_monitorService.Current.Signature != _lastSignature)
        {
            _lastSignature = _monitorService.Current.Signature;
            SelectForCurrentMonitors();
        }

        RememberMonitors();
    }

    private void SelectForCurrentMonitors()
    {
        var signature = _monitorService.Current.Signature;
        if (_configStore.Current.AutoSwitchProfiles && Active.MonitorSignature != signature
            && FindMatch(signature) is { } match)
        {
            Activate(match.Id);
        }
    }

    /// <returns>Profil dla tych ekranów, a gdy go nie ma – ogólny, niepowiązany z żadnymi.</returns>
    private LayoutProfile? FindMatch(string signature) =>
        FindLastUsed(profile => profile.MonitorSignature == signature)
        ?? FindLastUsed(profile => profile.MonitorSignature is null);

    private LayoutProfile? FindLastUsed(Func<LayoutProfile, bool> condition) =>
        All.Where(condition).MaxBy(profile => profile.LastUsedUtc);

    /// <summary>Zapamiętuje nazwy ekranów, żeby po odłączeniu można było powiedzieć, którego brakuje.</summary>
    private void RememberMonitors()
    {
        var current = _monitorService.Current;
        var disconnected = Active.KnownMonitors.Where(known => current.FindById(known.MonitorId) is null);
        Active.KnownMonitors = [.. current.Monitors, .. disconnected];
    }
}
