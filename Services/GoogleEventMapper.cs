using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Przekłada wydarzenia między Giorgiem a Kalendarzem Google. Godziny są w strefie tego komputera.</summary>
public static partial class GoogleEventMapper
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <returns>Null, gdy tego wydarzenia nie pokazujemy.</returns>
    public static CalendarEvent? Read(JsonObject source, string calendarId, bool isReadOnly)
    {
        string? Get(JsonNode? node, string name) => node?[name]?.GetValue<string>();

        var type = Get(source, "eventType") ?? "default";
        // Miejsce pracy to nie wydarzenie, a Google dodaje je na każdy dzień.
        if (type == "workingLocation")
            return null;
        if (source["attendees"] is JsonArray attendees
            && attendees.Any(person => person?["self"]?.GetValue<bool>() == true && Get(person, "responseStatus") == "declined"))
            return null;

        var item = new CalendarEvent
        {
            Title = Get(source, "summary") is { Length: > 0 } title ? title : "(bez tytułu)",
            Description = ToPlainText(Get(source, "description") ?? ""),
            Google = new GoogleEventLink(calendarId, Get(source, "id")!, Get(source, "recurringEventId"), isReadOnly || type is "birthday" or "fromGmail")
        };
        if (Get(source["start"], "date") is { } firstDay)
        {
            var start = DateOnly.Parse(firstDay, Culture);
            // Ostatni dzień jest w Google wyłączny.
            var end = Get(source["end"], "date") is { } lastDay ? DateOnly.Parse(lastDay, Culture).AddDays(-1) : start;
            return item with { Start = start, End = end < start ? start : end };
        }

        if (Get(source["start"], "dateTime") is not { } startText)
            return null;
        var from = ParseLocal(startText);
        var to = Get(source["end"], "dateTime") is { } endText ? ParseLocal(endText) : from;
        item = item with { Start = DateOnly.FromDateTime(from), End = DateOnly.FromDateTime(from), Time = ToMinutes(from) };
        if (to <= from)
            return item;
        var isMidnight = to.TimeOfDay == TimeSpan.Zero;
        return item with { End = DateOnly.FromDateTime(isMidnight ? to.AddDays(-1) : to), EndTime = ToMinutes(to) };
    }

    /// <param name="isPatch">Zmiana istniejącego wydarzenia: dawny rodzaj daty trzeba wtedy jawnie wyczyścić.</param>
    public static JsonObject Write(CalendarEvent item, CalendarFields fields, bool isPatch)
    {
        var result = new JsonObject();
        if (fields.HasFlag(CalendarFields.Title))
            result["summary"] = item.Title;
        if (fields.HasFlag(CalendarFields.Description))
            result["description"] = item.Description;
        if (!fields.HasFlag(CalendarFields.Schedule))
            return result;

        var zone = GetTimeZone();
        JsonObject CreateMoment(DateOnly date, TimeOnly? time)
        {
            var moment = new JsonObject();
            if (time is null || isPatch)
                moment["date"] = time is null ? date.ToString("yyyy-MM-dd", Culture) : null;
            if (time is not null || isPatch)
                moment["dateTime"] = time is { } clock ? date.ToDateTime(clock).ToString("yyyy-MM-dd'T'HH:mm:ss", Culture) : null;
            if (time is not null || isPatch)
                moment["timeZone"] = time is not null ? zone : null;
            return moment;
        }

        result["start"] = CreateMoment(item.Start, item.Time);
        result["end"] = item.Time is null
            ? CreateMoment(item.End.AddDays(1), null)
            : CreateMoment(item.EndTime == TimeOnly.MinValue ? item.End.AddDays(1) : item.End, item.EndTime ?? item.Time);
        if (item.Repeat != EventRepeat.None)
            result["recurrence"] = CreateRecurrence(item, zone);
        return result;
    }

    private static JsonArray CreateRecurrence(CalendarEvent item, string zone)
    {
        var rule = $"RRULE:FREQ={item.Repeat.ToString().ToUpperInvariant()}";
        if (item.RepeatInterval > 1)
            rule += $";INTERVAL={item.RepeatInterval.ToString(Culture)}";
        if (item.RepeatUntil is { } until)
        {
            rule += ";UNTIL=" + (item.Time is null ? until.ToString("yyyyMMdd", Culture)
                : until.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Local).ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", Culture));
        }

        var result = new JsonArray(rule);
        if (item.ExcludedDates.Count > 0)
        {
            result.Add(item.Time is { } time
                ? $"EXDATE;TZID={zone}:" + string.Join(',', item.ExcludedDates.Select(date => date.ToDateTime(time).ToString("yyyyMMdd'T'HHmmss", Culture)))
                : "EXDATE;VALUE=DATE:" + string.Join(',', item.ExcludedDates.Select(date => date.ToString("yyyyMMdd", Culture))));
        }

        return result;
    }

    private static string GetTimeZone()
    {
        var zone = TimeZoneInfo.Local;
        if (zone.HasIanaId)
            return zone.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var id) ? id : "UTC";
    }

    private static DateTime ParseLocal(string text) => DateTimeOffset.Parse(text, Culture).LocalDateTime;

    private static TimeOnly ToMinutes(DateTime moment) => new(moment.Hour, moment.Minute);

    /// <summary>Google przechowuje opisy z formatowaniem HTML.</summary>
    private static string ToPlainText(string text)
    {
        if (!Tag().IsMatch(text))
            return text.Trim();
        text = LineBreak().Replace(text, "\n");
        return WebUtility.HtmlDecode(Tag().Replace(text, "")).Trim();
    }

    [GeneratedRegex(@"</?[a-zA-Z][^<>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<br\s*/?>|</p>|</li>|</div>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();
}
