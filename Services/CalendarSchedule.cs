using Giorgio.Models;

namespace Giorgio.Services;

/// <param name="Start">Pierwszy dzień tego wystąpienia; różny od <c>Event.Start</c> dla powtórzeń.</param>
public sealed record CalendarOccurrence(CalendarEvent Event, DateOnly Start, DateOnly End);

/// <summary>Rozwija wydarzenia, także powtarzane, na konkretne dni.</summary>
public static class CalendarSchedule
{
    /// <summary>Zabezpieczenie przed odległymi datami z uszkodzonego pliku.</summary>
    private const int MaxSteps = 20_000;

    /// <returns>Wystąpienia obejmujące choć jeden dzień z zakresu (włącznie), od najwcześniejszego.</returns>
    public static IReadOnlyList<CalendarOccurrence> GetOccurrences(IEnumerable<CalendarEvent> events, DateOnly from, DateOnly to) =>
        [.. events
            .SelectMany(item => GetStarts(item, from, to).Select(start =>
                new CalendarOccurrence(item, start, AddDays(start, GetLength(item)))))
            .OrderBy(occurrence => occurrence.Start)
            .ThenBy(occurrence => occurrence.Event.Time)
            .ThenBy(occurrence => occurrence.Event.Title, StringComparer.CurrentCulture)];

    /// <summary>Kolejne daty rozpoczęcia od pierwszego wydarzenia, z pominięciem wykluczonych.</summary>
    public static IEnumerable<DateOnly> GetStarts(CalendarEvent item, DateOnly from, DateOnly to)
    {
        var length = GetLength(item);
        var interval = Math.Max(1, item.RepeatInterval);
        var first = 0;
        if (item.Repeat is EventRepeat.Daily or EventRepeat.Weekly)
        {
            // Codzienne powtórzenia sprzed lat przeskakujemy od razu.
            var step = (long)interval * (item.Repeat == EventRepeat.Weekly ? 7 : 1);
            first = (int)Math.Max(0, (from.DayNumber - length - item.Start.DayNumber) / step);
        }

        for (var i = first; i < first + MaxSteps; i++)
        {
            if (!TryGetStart(item, (long)i * interval, out var start, out var isPastEnd))
            {
                if (isPastEnd)
                    yield break;
                continue;
            }

            if (start > to || start > item.RepeatUntil)
                yield break;
            if (AddDays(start, length) >= from && !item.ExcludedDates.Contains(start))
                yield return start;
            if (item.Repeat == EventRepeat.None)
                yield break;
        }
    }

    /// <summary>31. dzień lub 29 lutego nie występuje w każdym miesiącu; takie powtórzenia są pomijane.</summary>
    private static bool TryGetStart(CalendarEvent item, long units, out DateOnly start, out bool isPastEnd)
    {
        start = item.Start;
        isPastEnd = false;
        if (units == 0)
            return true;

        if (item.Repeat is EventRepeat.Daily or EventRepeat.Weekly)
        {
            var day = item.Start.DayNumber + units * (item.Repeat == EventRepeat.Weekly ? 7 : 1);
            isPastEnd = day > DateOnly.MaxValue.DayNumber;
            if (isPastEnd)
                return false;
            start = DateOnly.FromDayNumber((int)day);
            return true;
        }

        var month = item.Start.Year * 12L + item.Start.Month - 1 + units * (item.Repeat == EventRepeat.Yearly ? 12 : 1);
        isPastEnd = month / 12 > DateOnly.MaxValue.Year;
        if (isPastEnd || item.Start.Day > DateTime.DaysInMonth((int)(month / 12), (int)(month % 12) + 1))
            return false;
        start = new DateOnly((int)(month / 12), (int)(month % 12) + 1, item.Start.Day);
        return true;
    }

    private static int GetLength(CalendarEvent item) => Math.Max(0, item.End.DayNumber - item.Start.DayNumber);

    private static DateOnly AddDays(DateOnly date, int days) =>
        DateOnly.FromDayNumber(Math.Min(date.DayNumber + days, DateOnly.MaxValue.DayNumber));
}
