using System.ComponentModel;
using System.Diagnostics;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Uruchamia akcje przypisane do widgetów.</summary>
public sealed class ClickActionService(Logger logger)
{
    private const int ErrorCancelledByUser = 1223;

    /// <returns>Komunikat błędu dla użytkownika albo null, gdy akcja się powiodła.</returns>
    public async Task<string?> ExecuteAsync(ActionConfig action)
    {
        // Kopia wartości: konfiguracja może się zmienić, zanim zadanie ruszy.
        var kind = action.Kind;
        var target = Environment.ExpandEnvironmentVariables(action.Target?.Trim().Trim('"') ?? "");
        if (kind == ClickActionKind.None)
            return null;
        // Pusty cel w Spotify oznacza otwarcie samej aplikacji.
        if (target.Length == 0 && kind != ClickActionKind.OpenSpotify)
            return "Ten widget nie ma ustawionego celu akcji.";

        // Dysk sieciowy lub wolna powłoka mogą zatrzymać wywołanie na wiele sekund.
        return await Task.Run(() => Launch(kind, target));
    }

    private string? Launch(ClickActionKind kind, string target)
    {
        try
        {
            var startInfo = new ProcessStartInfo { UseShellExecute = true };
            switch (kind)
            {
                case ClickActionKind.OpenFolder:
                    if (!Directory.Exists(target))
                        return Fail($"Nie znaleziono folderu:\n{target}");
                    startInfo.FileName = target;
                    break;

                case ClickActionKind.OpenFile:
                    if (!File.Exists(target))
                        return Fail($"Nie znaleziono pliku:\n{target}");
                    startInfo.FileName = target;
                    startInfo.WorkingDirectory = Path.GetDirectoryName(target) ?? "";
                    break;

                case ClickActionKind.OpenUri:
                    if (NormalizeUri(target) is not { } uri)
                        return Fail($"Niepoprawny adres:\n{target}");
                    startInfo.FileName = uri;
                    break;

                case ClickActionKind.OpenSpotify:
                    if (SpotifyLink.Parse(target) is not { } link)
                        return Fail($"To nie jest link ze Spotify:\n{target}");
                    startInfo.FileName = link.Uri;
                    break;

                default:
                    return Fail($"Nieznany rodzaj akcji: {kind}.");
            }

            using var process = Process.Start(startInfo);
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelledByUser)
        {
            return null;
        }
        catch (Exception ex)
        {
            var isSpotify = kind == ClickActionKind.OpenSpotify || target.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase);
            var hint = isSpotify
                ? "\n\nSprawdź, czy aplikacja Spotify jest zainstalowana."
                : "";
            return Fail($"Nie udało się otworzyć:\n{(target.Length > 0 ? target : "Spotify")}\n\n{ex.Message}{hint}", ex);
        }
    }

    /// <summary>Uzupełnia brakujące „https://”, a pozostałe schematy (np. spotify:) zostawia bez zmian.</summary>
    /// <returns>Adres gotowy do otwarcia albo null, gdy jest niepoprawny.</returns>
    public static string? NormalizeUri(string text)
    {
        // Uri uznałby „C:\plik.exe” za adres file:, a do plików służy osobna akcja.
        if (text.Any(char.IsWhiteSpace) || Path.IsPathRooted(text))
            return null;
        if (Uri.TryCreate(text, UriKind.Absolute, out _))
            return text;
        return text.Contains('.') && Uri.TryCreate("https://" + text, UriKind.Absolute, out _) ? "https://" + text : null;
    }

    private string Fail(string message, Exception? exception = null)
    {
        logger.Error($"Akcja kliknięcia nie powiodła się. {message.ReplaceLineEndings(" ")}", exception);
        return message;
    }
}
