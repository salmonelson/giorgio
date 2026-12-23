using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Giorgio.Services;

/// <summary>Google nie przyjmuje już zapisanego dostępu: wygasł albo użytkownik go cofnął.</summary>
public sealed class GoogleSignInRequiredException() : Exception("Google wymaga ponownego zalogowania.");

/// <summary>Logowanie się nie udało; komunikat jest dla użytkownika.</summary>
public sealed class GoogleSignInException(string message) : Exception(message);

/// <summary>
/// Logowanie do Google w przeglądarce użytkownika (OAuth dla aplikacji desktopowych z PKCE).
/// Hasło nigdy nie przechodzi przez Giorgia. Można używać z dowolnego wątku.
/// </summary>
public sealed class GoogleAuthService(HttpClient http)
{
    private const string EventsScope = "https://www.googleapis.com/auth/calendar.events";
    private const string CalendarListScope = "https://www.googleapis.com/auth/calendar.calendarlist.readonly";
    private const string AuthorizationUri = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenUri = "https://oauth2.googleapis.com/token";
    private const string RevokeUri = "https://oauth2.googleapis.com/revoke";
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromMinutes(2);

    private readonly (string Id, string Secret)? _client = ReadClient();
    private string? _refreshToken;
    private string? _accessToken;
    private DateTime _expiresUtc;

    /// <summary>Czy ta kompilacja zawiera identyfikator aplikacji wydany przez Google.</summary>
    public bool IsConfigured => _client is not null;

    public void Use(string? refreshToken)
    {
        _refreshToken = refreshToken;
        _accessToken = null;
    }

    /// <summary>Otwiera przeglądarkę i czeka, aż użytkownik się zaloguje.</summary>
    /// <returns>Token odświeżania do zapisania.</returns>
    public async Task<string> SignInAsync(CancellationToken cancellation)
    {
        var client = _client ?? throw new GoogleSignInException("Ta kompilacja nie ma identyfikatora aplikacji Google.");
        var verifier = CreateRandomText();
        var state = CreateRandomText();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirectUri = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var address = AuthorizationUri + "?" + await CreateForm(new()
        {
            ["client_id"] = client.Id,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = $"{EventsScope} {CalendarListScope}",
            ["code_challenge"] = ToBase64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["state"] = state,
            // Bez jawnej zgody Google przy kolejnym logowaniu potrafi nie wydać tokenu odświeżania.
            ["prompt"] = "select_account consent",
            ["access_type"] = "offline"
        }).ReadAsStringAsync(cancellation).ConfigureAwait(false);
        using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }))
        {
        }

        var code = await WaitForCodeAsync(listener, state, cancellation).ConfigureAwait(false);
        var tokens = await RequestTokensAsync(new()
        {
            ["client_id"] = client.Id, ["client_secret"] = client.Secret, ["code"] = code,
            ["code_verifier"] = verifier, ["grant_type"] = "authorization_code", ["redirect_uri"] = redirectUri
        }, cancellation).ConfigureAwait(false);

        // Na ekranie zgody każde uprawnienie można odznaczyć osobno.
        var scopes = (tokens["scope"]?.GetValue<string>() ?? "").Split(' ');
        if (!scopes.Contains(EventsScope) || !scopes.Contains(CalendarListScope))
            throw new GoogleSignInException("Zaznacz oba uprawnienia do kalendarza na stronie Google.");
        return _refreshToken = tokens["refresh_token"]?.GetValue<string>()
            ?? throw new GoogleSignInException("Google nie przyznał trwałego dostępu. Spróbuj ponownie.");
    }

    /// <param name="isRejected">Poprzedni token został odrzucony mimo ważnego terminu.</param>
    public async Task<string> GetAccessTokenAsync(bool isRejected, CancellationToken cancellation)
    {
        if (!isRejected && _accessToken is { } valid && DateTime.UtcNow < _expiresUtc)
            return valid;
        if (_client is not { } client || _refreshToken is not { } refreshToken)
            throw new GoogleSignInRequiredException();
        await RequestTokensAsync(new()
        {
            ["client_id"] = client.Id, ["client_secret"] = client.Secret,
            ["refresh_token"] = refreshToken, ["grant_type"] = "refresh_token"
        }, cancellation).ConfigureAwait(false);
        return _accessToken!;
    }

    /// <summary>Cofa dostęp aplikacji do konta.</summary>
    public async Task RevokeAsync(string refreshToken)
    {
        using var response = await http.PostAsync(RevokeUri, CreateForm(new() { ["token"] = refreshToken })).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    private async Task<JsonObject> RequestTokensAsync(Dictionary<string, string> values, CancellationToken cancellation)
    {
        using var response = await http.PostAsync(TokenUri, CreateForm(values), cancellation).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        if ((int)response.StatusCode >= 500)
            throw new HttpRequestException($"Google odpowiedział błędem {(int)response.StatusCode}.");
        JsonObject? json = null;
        try
        {
            json = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            // Np. strona logowania do hotelowego wi-fi zamiast odpowiedzi Google.
        }

        if (json is null)
            throw new HttpRequestException("Odpowiedź nie pochodzi od Google.");
        var error = json["error"]?.GetValue<string>();
        if (error == "invalid_grant")
            throw new GoogleSignInRequiredException();
        if (error is not null || json["access_token"] is null)
            throw new GoogleSignInException($"Google odrzucił logowanie ({error ?? "brak tokenu"}).");

        _accessToken = json["access_token"]!.GetValue<string>();
        _expiresUtc = DateTime.UtcNow + TimeSpan.FromSeconds(json["expires_in"]?.GetValue<int>() ?? 0) - ExpiryMargin;
        return json;
    }

    private static async Task<string> WaitForCodeAsync(TcpListener listener, string state, CancellationToken cancellation)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellation.Register(() => result.TrySetCanceled(cancellation));
        _ = AcceptAsync();
        return await result.Task.ConfigureAwait(false);

        async Task AcceptAsync()
        {
            try
            {
                while (!result.Task.IsCompleted)
                {
                    var connection = await listener.AcceptTcpClientAsync(cancellation).ConfigureAwait(false);
                    // Przeglądarki otwierają też połączenia na zapas, więc jedno nie może blokować pozostałych.
                    _ = HandleAsync(connection);
                }
            }
            catch (Exception ex)
            {
                // Po zakończonym logowaniu nasłuch jest zamykany i ten wyjątek nic już nie znaczy.
                result.TrySetException(ex);
            }
        }

        async Task HandleAsync(TcpClient connection)
        {
            using (connection)
            {
                try
                {
                    var stream = connection.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    var parts = (await reader.ReadLineAsync(cancellation).ConfigureAwait(false) ?? "").Split(' ');
                    // Zamknięcie połączenia z nieprzeczytanymi nagłówkami urwałoby odpowiedź w przeglądarce.
                    while (await reader.ReadLineAsync(cancellation).ConfigureAwait(false) is { Length: > 0 })
                    {
                    }

                    var query = parts.Length > 1 && parts[1].StartsWith("/?", StringComparison.Ordinal) ? ParseQuery(parts[1][2..]) : [];
                    // Inna strona w przeglądarce też może tu coś wysłać; prawdziwą odpowiedź poznajemy po state.
                    var isAnswer = query.GetValueOrDefault("state") == state;
                    var code = query.GetValueOrDefault("code");
                    await RespondAsync(stream, !isAnswer ? null
                        : code is null ? "Nie połączono kalendarza. Możesz zamknąć tę kartę."
                        : "Gotowe. Możesz zamknąć tę kartę i wrócić do Giorgia.", cancellation).ConfigureAwait(false);
                    if (!isAnswer)
                        return;
                    if (code is not null)
                        result.TrySetResult(code);
                    else
                        result.TrySetException(new GoogleSignInException("Logowanie zostało przerwane na stronie Google."));
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // Przeglądarka zamknęła zapasowe połączenie.
                }
            }
        }
    }

    /// <param name="message">Null oznacza, że pod tym adresem nic nie ma.</param>
    private static async Task RespondAsync(NetworkStream stream, string? message, CancellationToken cancellation)
    {
        var body = Encoding.UTF8.GetBytes(message is null ? ""
            : $"<!doctype html><meta charset=utf-8><title>Giorgio</title><body style=\"font:18px 'Segoe UI',sans-serif;text-align:center;margin-top:20vh\">{message}");
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {(message is null ? "404 Not Found" : "200 OK")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellation).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellation).ConfigureAwait(false);
    }

    private static Dictionary<string, string> ParseQuery(string query) => query.Split('&')
        .Select(part => part.Split('=', 2))
        .Where(part => part.Length == 2)
        .GroupBy(part => part[0])
        .ToDictionary(group => group.Key, group => WebUtility.UrlDecode(group.First()[1]));

    private static FormUrlEncodedContent CreateForm(Dictionary<string, string> values) => new(values);

    private static string CreateRandomText() => ToBase64Url(RandomNumberGenerator.GetBytes(48));

    private static string ToBase64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Plik z Google Cloud. „Sekret” aplikacji desktopowej z założenia nie jest tajny; chroni PKCE.</summary>
    private static (string, string)? ReadClient()
    {
        using var stream = typeof(GoogleAuthService).Assembly.GetManifestResourceStream("google-client.json");
        if (stream is null || JsonNode.Parse(stream)?["installed"] is not { } client)
            return null;
        return client["client_id"]?.GetValue<string>() is { } id ? (id, client["client_secret"]?.GetValue<string>() ?? "") : null;
    }
}
