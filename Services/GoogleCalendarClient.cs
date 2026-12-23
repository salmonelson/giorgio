using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Giorgio.Models;

namespace Giorgio.Services;

public sealed class GoogleApiException(HttpStatusCode status, string reason) : Exception($"Google odpowiedział błędem {(int)status} ({reason}).")
{
    public HttpStatusCode Status => status;

    /// <summary>Wydarzenia już nie ma.</summary>
    public bool IsGone => status is HttpStatusCode.NotFound or HttpStatusCode.Gone;

    /// <summary>Przejściowe ograniczenie albo awaria; to samo żądanie może się później udać.</summary>
    public bool IsTemporary => (int)status is 408 or 429 or >= 500
        || (status == HttpStatusCode.Forbidden && reason is "rateLimitExceeded" or "userRateLimitExceeded" or "quotaExceeded");
}

public sealed record GoogleCalendar(string Id, bool IsPrimary, bool IsReadOnly);

/// <param name="RemovedIds">Usunięte wydarzenia; identyfikator może też oznaczać całą serię.</param>
/// <param name="SyncToken">Od którego miejsca pobierać następnym razem.</param>
public sealed record GoogleChanges(IReadOnlyList<CalendarEvent> Events, IReadOnlyList<string> RemovedIds, string? SyncToken);

/// <summary>Żądania do Kalendarza Google. Można używać z dowolnego wątku.</summary>
public sealed class GoogleCalendarClient(HttpClient http, GoogleAuthService auth)
{
    private const string BaseUri = "https://www.googleapis.com/calendar/v3/";

    /// <summary>Kalendarze zaznaczone przez użytkownika w Google oraz główny.</summary>
    public async Task<IReadOnlyList<GoogleCalendar>> GetCalendarsAsync(CancellationToken cancellation)
    {
        var result = new List<GoogleCalendar>();
        string? page = null;
        do
        {
            var json = await SendAsync(HttpMethod.Get, "users/me/calendarList?maxResults=250" + CreatePageQuery(page), null, cancellation).ConfigureAwait(false);
            foreach (var item in GetItems(json))
            {
                var isPrimary = item["primary"]?.GetValue<bool>() == true;
                if (isPrimary || item["selected"]?.GetValue<bool>() == true)
                    result.Add(new GoogleCalendar(item["id"]!.GetValue<string>(), isPrimary, item["accessRole"]?.GetValue<string>() is not ("owner" or "writer")));
            }

            page = json["nextPageToken"]?.GetValue<string>();
        }
        while (page is not null);
        return result;
    }

    /// <param name="syncToken">Null: wszystko z podanego okresu; w przeciwnym razie tylko to, co się od tego czasu zmieniło.</param>
    public async Task<GoogleChanges> GetChangesAsync(
        GoogleCalendar calendar, string? syncToken, DateTime from, DateTime to, CancellationToken cancellation)
    {
        // Rozwinięcie serii po stronie Google obsługuje każdą regułę powtarzania, także te, których Giorgio nie zna.
        var query = $"{GetEventsUri(calendar.Id)}?singleEvents=true&maxResults=2500&maxAttendees=1"
            + (syncToken is null ? $"&timeMin={FormatUtc(from)}&timeMax={FormatUtc(to)}" : $"&syncToken={Uri.EscapeDataString(syncToken)}");
        var events = new List<CalendarEvent>();
        var removed = new List<string>();
        string? page = null;
        JsonObject json;
        do
        {
            json = await SendAsync(HttpMethod.Get, query + CreatePageQuery(page), null, cancellation).ConfigureAwait(false);
            foreach (var item in GetItems(json))
            {
                if (item["status"]?.GetValue<string>() != "cancelled" && GoogleEventMapper.Read(item, calendar.Id, calendar.IsReadOnly) is { } read)
                    events.Add(read);
                else
                    removed.Add(item["id"]!.GetValue<string>());
            }

            page = json["nextPageToken"]?.GetValue<string>();
        }
        while (page is not null);
        return new GoogleChanges(events, removed, json["nextSyncToken"]?.GetValue<string>());
    }

    /// <summary>Tworzy wydarzenie o podanym z góry identyfikatorze, więc ponowienie po zerwanym połączeniu nie zrobi duplikatu.</summary>
    public async Task InsertAsync(string calendarId, string eventId, CalendarEvent item, CancellationToken cancellation)
    {
        var body = GoogleEventMapper.Write(item, CalendarFields.All, isPatch: false);
        body["id"] = eventId;
        try
        {
            await SendAsync(HttpMethod.Post, GetEventsUri(calendarId), body, cancellation).ConfigureAwait(false);
        }
        catch (GoogleApiException ex) when (ex.Status == HttpStatusCode.Conflict)
        {
            await PatchAsync(calendarId, eventId, item, CalendarFields.All, cancellation).ConfigureAwait(false);
        }
    }

    public Task PatchAsync(string calendarId, string eventId, CalendarEvent item, CalendarFields fields, CancellationToken cancellation) =>
        SendAsync(HttpMethod.Patch, GetEventUri(calendarId, eventId), GoogleEventMapper.Write(item, fields, isPatch: true), cancellation);

    public Task DeleteAsync(string calendarId, string eventId, CancellationToken cancellation) =>
        SendAsync(HttpMethod.Delete, GetEventUri(calendarId, eventId), null, cancellation);

    private async Task<JsonObject> SendAsync(HttpMethod method, string uri, JsonObject? body, CancellationToken cancellation)
    {
        for (var isRetry = false; ; isRetry = true)
        {
            using var request = new HttpRequestMessage(method, BaseUri + uri);
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", await auth.GetAccessTokenAsync(isRejected: isRetry, cancellation).ConfigureAwait(false));
            if (body is not null)
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && !isRetry)
                continue;

            var text = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return text.Length == 0 ? [] : JsonNode.Parse(text) as JsonObject ?? [];
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new GoogleSignInRequiredException();
            throw new GoogleApiException(response.StatusCode, ReadReason(text));
        }
    }

    private static string ReadReason(string text)
    {
        try
        {
            return JsonNode.Parse(text)?["error"]?["errors"]?[0]?["reason"]?.GetValue<string>() ?? "nieznany";
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        {
            return "nieznany";
        }
    }

    private static IEnumerable<JsonObject> GetItems(JsonObject json) => (json["items"] as JsonArray ?? []).OfType<JsonObject>();

    private static string CreatePageQuery(string? page) => page is null ? "" : $"&pageToken={Uri.EscapeDataString(page)}";

    private static string GetEventsUri(string calendarId) => $"calendars/{Uri.EscapeDataString(calendarId)}/events";

    private static string GetEventUri(string calendarId, string eventId) => $"{GetEventsUri(calendarId)}/{Uri.EscapeDataString(eventId)}";

    private static string FormatUtc(DateTime moment) => moment.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
