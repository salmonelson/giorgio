using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

public sealed record CalendarDayEvent(CalendarEvent Event, string When)
{
    public string Title => Event.Title;
    public string Description => Event.Description;
    public bool HasDescription => Description.Length > 0;
    public bool CanEdit => Event.Google is not { IsReadOnly: true };
}

/// <summary>Panel jednego dnia: lista wydarzeń albo formularz dodawania i zmiany.</summary>
public sealed partial class CalendarDayViewModel : ObservableObject
{
    private static readonly string[] TimeFormats = ["H:mm", "H.mm", "HHmm", "%H"];

    private static readonly IReadOnlyList<Option<EventRepeat>> RepeatOptions =
    [
        new(EventRepeat.None, "Jednorazowo"),
        new(EventRepeat.Daily, "Codziennie"),
        new(EventRepeat.Weekly, "Co tydzień"),
        new(EventRepeat.Monthly, "Co miesiąc"),
        new(EventRepeat.Yearly, "Co rok")
    ];

    private readonly CalendarStore _store;
    private CalendarEvent? _edited;
    private (string, string, string, string, EventRepeat) _initialValues;

    public CalendarDayViewModel(CalendarContentViewModel calendar, CalendarStore store, DateOnly date)
    {
        Calendar = calendar;
        _store = store;
        Date = date;
        Refresh();
    }

    /// <summary>Formularz się zamknął i dzień nie ma już czego pokazać.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Kolory i czcionka kalendarza, z którego wysunął się panel.</summary>
    public CalendarContentViewModel Calendar { get; }
    public DateOnly Date { get; }

    public string DateTitle
    {
        get
        {
            var culture = CultureInfo.CurrentCulture;
            var text = Date.ToString("dddd, d MMMM", culture);
            return char.ToUpper(text[0], culture) + text[1..];
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<CalendarDayEvent> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsList))]
    public partial bool IsForm { get; private set; }
    public bool IsList => !IsForm;

    public bool CanDelete => _edited is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    public partial string Description { get; set; } = "";

    /// <summary>Puste pole oznacza wydarzenie całodniowe.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartInvalid), nameof(IsEndInvalid))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string StartText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartInvalid), nameof(IsEndInvalid))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string EndText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatLabel))]
    public partial EventRepeat Repeat { get; set; }

    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    /// <summary>Wystąpienie serii z Google zmienia się pojedynczo, a sama seria pozostaje.</summary>
    private bool IsSeriesPart => _edited?.Google?.SeriesId is not null;
    private bool CanChangeRepeat() => !IsSeriesPart;

    public string RepeatLabel => IsSeriesPart ? "Tylko ten raz" : RepeatOptions.First(option => option.Value == Repeat).Label;

    public bool IsStartInvalid => !IsTimeValid(StartText) || (IsBlank(StartText) && !IsBlank(EndText));

    /// <summary>Wydarzenie jednodniowe nie może skończyć się przed początkiem.</summary>
    public bool IsEndInvalid => !IsTimeValid(EndText)
        || (ParseTime(EndText) is { } end && ParseTime(StartText) is { } start && end <= start && end != TimeOnly.MinValue && !(_edited?.End > _edited?.Start));

    /// <summary>W formularzu jest coś, czego nie wolno zgubić.</summary>
    public bool HasUnsavedChanges => IsForm && GetValues() != _initialValues;

    /// <summary>Odczytuje listę na nowo, np. po zmianie w innym widgecie.</summary>
    public void Refresh() => Items =
    [
        .. CalendarSchedule.GetOccurrences(_store.Events, Date, Date).Select(occurrence => new CalendarDayEvent(occurrence.Event, Describe(occurrence)))
    ];

    /// <summary>Otwiera pusty formularz z treścią przeniesioną z innego dnia, jeśli użytkownik zdążył coś wpisać.</summary>
    public void BeginAdd(CalendarDayViewModel? previous)
    {
        BeginForm(null);
        if (previous is not { HasUnsavedChanges: true, CanDelete: false })
            return;
        (Title, Description, StartText, EndText, Repeat) = previous.GetValues();
    }

    [RelayCommand]
    private void Add() => BeginForm(null);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit(CalendarDayEvent item) => BeginForm(item.Event);

    private static bool CanEdit(CalendarDayEvent? item) => item?.CanEdit == true;

    [RelayCommand(CanExecute = nameof(CanChangeRepeat))]
    private void ChangeRepeat() => Repeat = (EventRepeat)(((int)Repeat + 1) % RepeatOptions.Count);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var item = (_edited ?? new CalendarEvent { Start = Date, End = Date }) with
        {
            Title = Title.Trim(), Description = Description.Trim(), Time = ParseTime(StartText), EndTime = ParseTime(EndText)
        };
        // Zmieniony rodzaj powtarzania unieważnia odstęp, koniec i wyjątki dawnego.
        if (item.Repeat != Repeat)
            item = item with { Repeat = Repeat, RepeatInterval = 1, RepeatUntil = null, ExcludedDates = [] };
        Finish(_edited is null ? _store.Add(item) : _store.Update(_edited, item));
    }

    private bool CanSave() => !IsBlank(Title) && !IsStartInvalid && !IsEndInvalid;

    /// <summary>Z powtarzanego wydarzenia usuwa tylko wystąpienie, które obejmuje ten dzień.</summary>
    [RelayCommand]
    private void Delete()
    {
        if (_edited is not { } item)
            return;
        if (item.Repeat == EventRepeat.None)
            Finish(_store.Remove(item.Id));
        else if (CalendarSchedule.GetStarts(item, Date, Date).Cast<DateOnly?>().FirstOrDefault() is { } start)
            Finish(_store.Update(item, item with { ExcludedDates = [.. item.ExcludedDates, start] }));
    }

    [RelayCommand]
    private void Cancel() => CloseForm();

    private void BeginForm(CalendarEvent? item)
    {
        _edited = item;
        Title = item?.Title ?? "";
        Description = item?.Description ?? "";
        StartText = FormatTime(item?.Time);
        EndText = FormatTime(item?.EndTime);
        Repeat = item?.Repeat ?? EventRepeat.None;
        ErrorText = null;
        _initialValues = GetValues();
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(RepeatLabel));
        ChangeRepeatCommand.NotifyCanExecuteChanged();
        IsForm = true;
    }

    private void Finish(bool isSaved)
    {
        if (isSaved)
            CloseForm();
        else
            ErrorText = "Nie udało się zapisać kalendarza.";
    }

    private void CloseForm()
    {
        _edited = null;
        Refresh();
        IsForm = false;
        if (Items.Count == 0)
            CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private (string, string, string, string, EventRepeat) GetValues() => (Title, Description, StartText, EndText, Repeat);

    private string Describe(CalendarOccurrence occurrence)
    {
        var item = occurrence.Event;
        if (occurrence.Start == occurrence.End)
            return item.Time is null ? "Cały dzień" : FormatTime(item.Time) + (item.EndTime is null ? "" : $" – {FormatTime(item.EndTime)}");

        string DescribeEdge(DateOnly date, TimeOnly? time) =>
            date.ToString("d MMM", CultureInfo.CurrentCulture) + (time is null ? "" : $" {FormatTime(time)}");
        return $"{DescribeEdge(occurrence.Start, item.Time)} – {DescribeEdge(occurrence.End, item.EndTime)}";
    }

    private static bool IsBlank(string text) => string.IsNullOrWhiteSpace(text);

    private static bool IsTimeValid(string text) => IsBlank(text) || ParseTime(text) is not null;

    private static string FormatTime(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";

    private static TimeOnly? ParseTime(string text) => TimeOnly.TryParseExact(
        text.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}
