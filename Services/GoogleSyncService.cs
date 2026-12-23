using System.Net.Http;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Giorgio.Models;

namespace Giorgio.Services;

public enum GoogleSyncStatus
{
    Disconnected,
    SigningIn,
    Syncing,
    UpToDate,

    /// <summary>Brak sieci albo awaria; kolejna próba nastąpi sama.</summary>
    Offline,
    SignInRequired
}

/// <summary>
/// Utrzymuje wspólny kalendarz i Kalendarz Google w tym samym stanie. Zmiany zrobione bez sieci czekają
/// w pliku kalendarza. Używać z wątku UI.
/// </summary>
public sealed class GoogleSyncService : IDisposable
{
    private const int MonthsBack = 12;
    private const int MonthsAhead = 24;
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    private readonly CalendarStore _store;
    private readonly AppPaths _paths;
    private readonly Logger _logger;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly GoogleAuthService _auth;
    private readonly GoogleCalendarClient _client;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly DispatcherTimer _editTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private GoogleAccount? _account;
    private CancellationTokenSource _cancellation = new();
    private CancellationTokenSource? _signIn;
    private bool _isSyncing;
    private bool _syncAgain;

    public GoogleSyncService(CalendarStore store, AppPaths paths, Logger logger)
    {
        (_store, _paths, _logger) = (store, paths, logger);
        _auth = new GoogleAuthService(_http);
        _client = new GoogleCalendarClient(_http, _auth);
        _pollTimer.Tick += (_, _) => SyncNow();
        _editTimer.Tick += (_, _) =>
        {
            _editTimer.Stop();
            SyncNow();
        };
    }

    public event EventHandler? StatusChanged;

    /// <summary>Połączenie, które działało, wymaga teraz ponownego logowania.</summary>
    public event EventHandler? SignInLost;

    public bool IsConfigured => _auth.IsConfigured;
    public bool IsConnected => _account is not null;
    public string? AccountName => _account?.Name;
    public GoogleSyncStatus Status { get; private set; }
    public DateTime? LastSync { get; private set; }

    /// <summary>Dlaczego nie udało się ostatnie logowanie.</summary>
    public string? SignInError { get; private set; }

    public void Start()
    {
        _store.Edited += OnEdited;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        if (!IsConfigured || (_account = LoadAccount()) is not { } account)
            return;
        _auth.Use(Unprotect(account.ProtectedToken));
        _pollTimer.Start();
        SyncNow();
    }

    public void Dispose()
    {
        _store.Edited -= OnEdited;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        _pollTimer.Stop();
        _editTimer.Stop();
        _signIn?.Cancel();
        _cancellation.Cancel();
        _http.Dispose();
    }

    /// <summary>Loguje w przeglądarce. Nie rzuca wyjątków: przyczyna niepowodzenia jest w <see cref="SignInError"/>.</summary>
    public async Task ConnectAsync()
    {
        if (_signIn is not null || !IsConfigured)
            return;
        // Trwająca synchronizacja używa jeszcze poprzedniego dostępu.
        StopSync();
        SignInError = null;
        using var signIn = _signIn = new CancellationTokenSource(SignInTimeout);
        SetStatus(GoogleSyncStatus.SigningIn);
        try
        {
            var token = await _auth.SignInAsync(signIn.Token);
            var calendars = await _client.GetCalendarsAsync(signIn.Token);
            var name = calendars.First(calendar => calendar.IsPrimary).Id;
            // Wydarzenia poprzedniego konta nie należą do nowego.
            if (_account?.Name != name)
                _store.ForgetGoogle();
            _account = new GoogleAccount { Name = name, ProtectedToken = Protect(token) };
            SaveAccount();
            _pollTimer.Start();
        }
        catch (Exception ex)
        {
            var isCancelled = signIn.IsCancellationRequested;
            if (!isCancelled)
                _logger.Warning("Logowanie do Google się nie udało.", ex);
            SignInError = isCancelled ? null : ex is GoogleSignInException ? ex.Message : "Nie udało się połączyć z Google.";
            // Nieudana próba nie może zepsuć połączenia, które już było.
            _auth.Use(_account is { } previous ? Unprotect(previous.ProtectedToken) : null);
        }
        finally
        {
            _signIn = null;
        }

        SetStatus(GoogleSyncStatus.Disconnected);
        SyncNow();
    }

    public void CancelSignIn() => _signIn?.Cancel();

    /// <summary>Odłącza konto. Wydarzenia zostają w Google, a tutaj tylko te, których jeszcze nie wysłano.</summary>
    public void Disconnect()
    {
        if (_account is not { } account)
            return;
        StopSync();
        _pollTimer.Stop();
        try
        {
            _store.ForgetGoogle();
            File.Delete(_paths.GoogleFile);
            File.Delete(AtomicFile.GetBackupPath(_paths.GoogleFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error("Nie udało się usunąć danych konta Google.", ex);
        }

        _account = null;
        LastSync = null;
        _auth.Use(null);
        if (Unprotect(account.ProtectedToken) is { } token)
            _ = RevokeAsync(token);
        SetStatus(GoogleSyncStatus.Disconnected);
    }

    public async void SyncNow()
    {
        if (_account is null || _signIn is not null)
            return;
        _syncAgain = true;
        if (_isSyncing)
            return;

        _isSyncing = true;
        try
        {
            while (_syncAgain && _account is { } account && _signIn is null)
            {
                _syncAgain = false;
                var cancellation = _cancellation.Token;
                SetStatus(GoogleSyncStatus.Syncing);
                var status = await TrySyncAsync(account, cancellation);
                if (cancellation.IsCancellationRequested)
                    continue;
                var wasLost = status == GoogleSyncStatus.SignInRequired;
                if (wasLost)
                    _pollTimer.Stop();
                SetStatus(status);
                if (wasLost)
                    SignInLost?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private async Task<GoogleSyncStatus> TrySyncAsync(GoogleAccount account, CancellationToken cancellation)
    {
        try
        {
            await SyncAsync(account, cancellation);
            LastSync = DateTime.Now;
            return GoogleSyncStatus.UpToDate;
        }
        catch (GoogleSignInRequiredException)
        {
            return GoogleSyncStatus.SignInRequired;
        }
        catch (Exception ex)
        {
            // Przerwane przez rozłączenie; brak sieci jest zwyczajny i nie zasługuje na wpis co kilka minut.
            if (!cancellation.IsCancellationRequested && ex is not (HttpRequestException or OperationCanceledException))
                _logger.Warning("Synchronizacja z Kalendarzem Google się nie udała.", ex);
            return GoogleSyncStatus.Offline;
        }
    }

    private async Task SyncAsync(GoogleAccount account, CancellationToken cancellation)
    {
        var calendars = await _client.GetCalendarsAsync(cancellation);
        cancellation.ThrowIfCancellationRequested();

        // Google pamięta okres z pierwszego pobrania, więc co miesiąc trzeba go przesunąć.
        var month = DateOnly.FromDateTime(DateTime.Today.AddDays(1 - DateTime.Today.Day));
        if (account.SyncedMonth != month || _store.WasReset)
            account.SyncTokens.Clear();
        account.SyncedMonth = month;

        var series = await PushAsync(account, calendars.First(calendar => calendar.IsPrimary).Id, cancellation);

        var changes = new List<(GoogleCalendar Calendar, GoogleChanges Changes, bool IsFull)>();
        foreach (var calendar in calendars)
        {
            var token = account.SyncTokens.GetValueOrDefault(calendar.Id);
            GoogleChanges result;
            try
            {
                result = await PullAsync(calendar, token, month, cancellation);
            }
            catch (GoogleApiException ex) when (ex.IsGone && token is not null)
            {
                // Punkt, od którego pobieraliśmy, wygasł.
                token = null;
                result = await PullAsync(calendar, null, month, cancellation);
            }
            catch (GoogleApiException ex) when (!ex.IsTemporary)
            {
                // Jeden niedostępny kalendarz (np. cofnięte udostępnienie) nie może zatrzymać pozostałych.
                _logger.Warning("Pominięto jeden z kalendarzy Google.", ex);
                continue;
            }

            changes.Add((calendar, result, token is null));
        }

        cancellation.ThrowIfCancellationRequested();
        var knownIds = calendars.Select(calendar => calendar.Id).ToHashSet();
        if (series.Count > 0 || changes.Exists(change => change.IsFull || change.Changes.Events.Count + change.Changes.RemovedIds.Count > 0)
            || _store.AllEvents.Any(item => item.Google is { } link && !knownIds.Contains(link.CalendarId)))
        {
            _store.ApplySync(events => Merge(events, series, changes, knownIds));
        }

        // Dopiero po zapisaniu wydarzeń: przerwanie między zapisami powtórzy pobieranie, zamiast coś pominąć.
        foreach (var (calendar, result, _) in changes)
        {
            if (result.SyncToken is { } next)
                account.SyncTokens[calendar.Id] = next;
        }

        foreach (var id in account.SyncTokens.Keys.Except(knownIds).ToList())
            account.SyncTokens.Remove(id);
        SaveAccount();
        _store.ConfirmReset();
    }

    private Task<GoogleChanges> PullAsync(GoogleCalendar calendar, string? token, DateOnly month, CancellationToken cancellation) =>
        _client.GetChangesAsync(calendar, token, month.AddMonths(-MonthsBack).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local),
            month.AddMonths(MonthsAhead).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local), cancellation);

    /// <summary>Wysyła lokalne zmiany.</summary>
    /// <returns>Wysłane wydarzenia powtarzane; zastąpią je wystąpienia pobrane z Google.</returns>
    private async Task<List<CalendarEvent>> PushAsync(GoogleAccount account, string primaryId, CancellationToken cancellation)
    {
        var series = new List<CalendarEvent>();
        foreach (var item in _store.AllEvents.Where(item => item.Google is null || item.HasUnsentChanges).ToList())
        {
            var link = item.Google ?? new GoogleEventLink(primaryId, item.Id.ToString("N"), null, IsReadOnly: false);
            var sent = item with { Google = link, UnsentFields = CalendarFields.None };
            try
            {
                if (item.IsDeleted)
                    await _client.DeleteAsync(link.CalendarId, link.EventId, cancellation);
                else if (item.Google is null)
                    await _client.InsertAsync(link.CalendarId, link.EventId, item, cancellation);
                else
                    await _client.PatchAsync(link.CalendarId, link.EventId, item, item.UnsentFields, cancellation);
            }
            catch (GoogleApiException ex) when (item.Google is null && !ex.IsTemporary)
            {
                // Zostaje na tym komputerze i nie zatrzymuje reszty; spróbujemy znowu następnym razem.
                _logger.Warning("Google nie przyjął nowego wydarzenia.", ex);
                continue;
            }
            catch (GoogleApiException ex) when (!ex.IsTemporary)
            {
                if (!ex.IsGone)
                {
                    // Np. cudze spotkanie: ponawianie nic nie da, więc wraca wersja z Google.
                    _logger.Warning("Google nie przyjął zmiany wydarzenia.", ex);
                    account.SyncTokens.Remove(link.CalendarId);
                }
                else if (!item.IsDeleted)
                {
                    sent = item with { IsDeleted = true };
                }

                cancellation.ThrowIfCancellationRequested();
                _store.ApplySync(events => ex.IsGone || sent.IsDeleted
                    ? [.. events.Where(existing => existing.Id != item.Id)]
                    : [.. events.Select(existing => ReferenceEquals(existing, item) ? sent : existing)]);
                continue;
            }

            cancellation.ThrowIfCancellationRequested();
            if (item.IsDeleted)
                _store.ApplySync(events => [.. events.Where(existing => existing.Id != item.Id)]);
            else if (item.Repeat != EventRepeat.None)
                series.Add(sent);
            else
                _store.ApplySync(events => Confirm(events, item, sent));
        }

        return series;
    }

    /// <summary>Oznacza wydarzenie jako wysłane, z uwzględnieniem tego, co użytkownik zrobił z nim w trakcie wysyłania.</summary>
    private static List<CalendarEvent> Confirm(IReadOnlyList<CalendarEvent> events, CalendarEvent item, CalendarEvent sent)
    {
        var index = events.ToList().FindIndex(existing => existing.Id == item.Id);
        // Usunięte w trakcie tworzenia: w Google już jest, więc trzeba je tam skasować.
        if (index < 0)
            return [.. events, sent with { IsDeleted = true }];
        var current = events[index];
        var updated = ReferenceEquals(current, item) ? sent
            : current with { Google = sent.Google, UnsentFields = item.Google is null ? CalendarFields.All : current.UnsentFields };
        return [.. events.Take(index), updated, .. events.Skip(index + 1)];
    }

    private static List<CalendarEvent> Merge(
        IReadOnlyList<CalendarEvent> events, List<CalendarEvent> series,
        List<(GoogleCalendar Calendar, GoogleChanges Changes, bool IsFull)> changes, HashSet<string> knownIds)
    {
        var result = events.Where(item => item.Google is null || knownIds.Contains(item.Google.CalendarId)).ToList();
        foreach (var sent in series)
        {
            // Usuniętą w trakcie wysyłania serię trzeba jeszcze skasować w Google.
            if (result.RemoveAll(item => item.Id == sent.Id) == 0)
                result.Add(sent with { IsDeleted = true });
        }

        foreach (var (calendar, change, isFull) in changes)
        {
            var removed = change.RemovedIds.ToHashSet();
            var incoming = change.Events.DistinctBy(item => item.Google!.EventId).ToDictionary(item => item.Google!.EventId);
            var merged = new List<CalendarEvent>(result.Count);
            foreach (var item in result)
            {
                if (item.Google is not { } link || link.CalendarId != calendar.Id)
                {
                    merged.Add(item);
                }
                else if (incoming.Remove(link.EventId, out var fresh))
                {
                    // Niewysłana zmiana jest nowsza; identyfikator zostaje, bo może go używać otwarty formularz.
                    merged.Add(item.HasUnsentChanges ? item : fresh with { Id = item.Id });
                }
                else if (item.HasUnsentChanges
                    || (!isFull && !removed.Contains(link.EventId) && !(link.SeriesId is { } seriesId && removed.Contains(seriesId))))
                {
                    merged.Add(item);
                }
            }

            merged.AddRange(incoming.Values);
            result = merged;
        }

        return result;
    }

    private void OnEdited(object? sender, EventArgs e)
    {
        if (!IsConnected || Status == GoogleSyncStatus.SignInRequired)
            return;
        _editTimer.Stop();
        _editTimer.Start();
    }

    // Zdarzenie przychodzi z innego wątku.
    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable)
            _dispatcher.BeginInvoke(() =>
            {
                if (Status == GoogleSyncStatus.Offline)
                    SyncNow();
            });
    }

    private void StopSync()
    {
        _cancellation.Cancel();
        _cancellation = new CancellationTokenSource();
        _editTimer.Stop();
    }

    private async Task RevokeAsync(string token)
    {
        try
        {
            await _auth.RevokeAsync(token);
        }
        catch (Exception ex)
        {
            _logger.Warning("Nie udało się cofnąć dostępu w Google. Można to zrobić w ustawieniach konta.", ex);
        }
    }

    private void SetStatus(GoogleSyncStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private GoogleAccount? LoadAccount()
    {
        try
        {
            return File.Exists(_paths.GoogleFile)
                ? JsonSerializer.Deserialize<GoogleAccount>(File.ReadAllText(_paths.GoogleFile), ConfigStore.JsonOptions) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.Error("Nie udało się wczytać połączenia z Google.", ex);
            return null;
        }
    }

    private void SaveAccount() =>
        AtomicFile.Write(_paths.GoogleFile, JsonSerializer.SerializeToUtf8Bytes(_account, ConfigStore.JsonOptions));

    /// <summary>Szyfruje kluczem konta Windows: skopiowany plik jest bezużyteczny na innym komputerze.</summary>
    private static string Protect(string token) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));

    /// <returns>Null, gdy pliku nie zaszyfrowano na tym koncie; trzeba się wtedy zalogować ponownie.</returns>
    private static string? Unprotect(string text)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private sealed class GoogleAccount
    {
        public string Name { get; set; } = "";
        public string ProtectedToken { get; set; } = "";
        public DateOnly SyncedMonth { get; set; }

        /// <summary>Punkt, od którego pobierać zmiany, osobno dla każdego kalendarza.</summary>
        public Dictionary<string, string> SyncTokens { get; set; } = [];
    }
}
