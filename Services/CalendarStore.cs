using System.Globalization;
using System.Text.Json;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>
/// Jeden kalendarz wspólny dla wszystkich widgetów i layoutów. Ma własny plik, więc wydarzenia
/// nie znikają razem z widgetem ani layoutem. Używać z wątku UI.
/// </summary>
public sealed class CalendarStore(AppPaths paths, Logger logger)
{
    private List<CalendarEvent> _events = [];

    /// <summary>Wydarzenia do pokazania.</summary>
    public IEnumerable<CalendarEvent> Events => _events.Where(item => !item.IsDeleted);

    /// <summary>Wszystko, także usunięte wydarzenia, o których Google jeszcze nie wie.</summary>
    public IReadOnlyList<CalendarEvent> AllEvents => _events;

    /// <summary>Zapisane wydarzenia przepadły, więc te z Google trzeba pobrać od początku.</summary>
    public bool WasReset { get; private set; }

    /// <summary>Zgłaszane po każdej zapisanej zmianie.</summary>
    public event EventHandler? Changed;

    /// <summary>Zmianę zrobił użytkownik, więc trzeba ją wysłać.</summary>
    public event EventHandler? Edited;

    /// <summary>Wczytuje kalendarz. Nieczytelny plik odkłada na bok i sięga po ostatnią kopię.</summary>
    /// <remarks>Błędy dostępu przepuszcza: plik może być poprawny, a późniejszy zapis by go skasował.</remarks>
    public void Load()
    {
        if (!File.Exists(paths.CalendarFile))
        {
            WasReset = true;
            return;
        }

        try
        {
            _events = Read(paths.CalendarFile);
        }
        catch (JsonException ex)
        {
            var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var brokenFile = Path.Combine(paths.Root, $"calendar.broken.{timestamp}.json");
            File.Move(paths.CalendarFile, brokenFile);
            logger.Error($"Kalendarz jest nieczytelny. Przeniesiono go do {brokenFile}.", ex);
            LoadBackup();
            WasReset = true;
        }
    }

    /// <returns>False, gdy zapis się nie udał; kalendarz pozostaje wtedy bez zmian.</returns>
    public bool Add(CalendarEvent item) => SaveEdit([.. _events, item]);

    /// <summary>Wprowadza tylko to, co użytkownik zmienił: reszta mogła się w tym czasie zmienić w Google.</summary>
    /// <param name="original">Wydarzenie z chwili otwarcia formularza.</param>
    /// <inheritdoc cref="Add"/>
    public bool Update(CalendarEvent original, CalendarEvent edited)
    {
        // Usunięte w międzyczasie w Google: zapisana przez użytkownika wersja wraca jako nowe wydarzenie.
        if (_events.Find(item => item.Id == original.Id && !item.IsDeleted) is not { } current)
            return Add(edited with { Id = Guid.NewGuid(), Google = null, UnsentFields = CalendarFields.None });

        var fields = CalendarFields.None;
        if (edited.Title != original.Title)
        {
            fields |= CalendarFields.Title;
            current = current with { Title = edited.Title };
        }

        if (edited.Description != original.Description)
        {
            fields |= CalendarFields.Description;
            current = current with { Description = edited.Description };
        }

        if ((edited.Start, edited.End, edited.Time, edited.EndTime, edited.Repeat) != (original.Start, original.End, original.Time, original.EndTime, original.Repeat)
            || !ReferenceEquals(edited.ExcludedDates, original.ExcludedDates))
        {
            fields |= CalendarFields.Schedule;
            current = current with
            {
                Start = edited.Start, End = edited.End, Time = edited.Time, EndTime = edited.EndTime, Repeat = edited.Repeat,
                RepeatInterval = edited.RepeatInterval, RepeatUntil = edited.RepeatUntil, ExcludedDates = edited.ExcludedDates
            };
        }

        if (fields == CalendarFields.None)
            return true;
        if (current.Google is not null)
            current = current with { UnsentFields = current.UnsentFields | fields };
        return SaveEdit(_events.ConvertAll(item => item.Id == current.Id ? current : item));
    }

    /// <inheritdoc cref="Add"/>
    public bool Remove(Guid id) => SaveEdit(
    [
        .. _events.Where(item => item.Id != id || item.Google is not null)
            .Select(item => item.Id == id ? item with { IsDeleted = true } : item)
    ]);

    /// <summary>Zapisuje wynik synchronizacji. W odróżnieniu od zmian użytkownika nie wywołuje kolejnej.</summary>
    /// <param name="change">Dostaje bieżące wydarzenia, bo użytkownik mógł je zmienić w trakcie rozmowy z Google.</param>
    /// <exception cref="IOException">Nie udało się zapisać pliku.</exception>
    public void ApplySync(Func<IReadOnlyList<CalendarEvent>, List<CalendarEvent>> change)
    {
        if (!Save(change(_events)))
            throw new IOException("Nie udało się zapisać kalendarza.");
    }

    /// <summary>Usuwa z dysku wszystko, co pobrano z Google. Zostają wydarzenia, których jeszcze tam nie wysłano.</summary>
    /// <exception cref="IOException">Nie udało się zmienić plików.</exception>
    public void ForgetGoogle()
    {
        ApplySync(events => [.. events.Where(item => item.Google is null)]);
        // Kopia zapasowa ma jeszcze poprzednią zawartość, razem z wydarzeniami z konta.
        File.Delete(AtomicFile.GetBackupPath(paths.CalendarFile));
    }

    public void ConfirmReset() => WasReset = false;

    private bool SaveEdit(List<CalendarEvent> events)
    {
        if (!Save(events))
            return false;
        Edited?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool Save(List<CalendarEvent> events)
    {
        try
        {
            AtomicFile.Write(paths.CalendarFile, JsonSerializer.SerializeToUtf8Bytes(events, ConfigStore.JsonOptions));
        }
        catch (Exception ex)
        {
            logger.Error("Nie udało się zapisać kalendarza.", ex);
            return false;
        }

        _events = events;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void LoadBackup()
    {
        var backup = AtomicFile.GetBackupPath(paths.CalendarFile);
        if (!File.Exists(backup))
            return;
        try
        {
            _events = Read(backup);
        }
        catch (JsonException ex)
        {
            logger.Error("Kopia kalendarza też jest nieczytelna.", ex);
        }
    }

    private static List<CalendarEvent> Read(string path) =>
    [
        .. (JsonSerializer.Deserialize<List<CalendarEvent?>>(File.ReadAllText(path), ConfigStore.JsonOptions) ?? [])
            .OfType<CalendarEvent>()
            .DistinctBy(item => item.Id)
            .Select(item => item with { End = item.End < item.Start ? item.Start : item.End, RepeatInterval = Math.Max(1, item.RepeatInterval) })
    ];
}
