namespace Giorgio.Services;

/// <summary>Zamienia to, co użytkownik skopiuje ze Spotify lub wpisze, na adres otwierany przez aplikację Spotify.</summary>
/// <param name="Uri">Adres do uruchomienia.</param>
/// <param name="Description">Opis dla użytkownika: co się otworzy.</param>
public sealed record SpotifyLink(string Uri, string Description)
{
    private static readonly Dictionary<string, string> KindNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["track"] = "utwór",
        ["album"] = "album",
        ["playlist"] = "playlistę",
        ["artist"] = "wykonawcę",
        ["show"] = "podcast",
        ["episode"] = "odcinek podcastu",
        ["user"] = "profil użytkownika"
    };

    /// <returns>Null, gdy tekst jest adresem, ale nie ze Spotify.</returns>
    public static SpotifyLink? Parse(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0)
            return new SpotifyLink("spotify:", "Otworzy aplikację Spotify.");

        if (text.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = text.Split(':');
            return text.Any(char.IsWhiteSpace) ? null : new SpotifyLink(text, Describe(parts.Length > 1 ? parts[1] : ""));
        }

        // Skopiowany adres bywa bez „https://”.
        var candidate = text.Contains("://") ? text
            : text.StartsWith("open.spotify.com/", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("spotify.link/", StringComparison.OrdinalIgnoreCase) ? "https://" + text
            : null;
        if (candidate is not null)
            return System.Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ? FromWebLink(uri) : null;

        return new SpotifyLink("spotify:search:" + System.Uri.EscapeDataString(text), $"Otworzy wyszukiwanie „{text}” w Spotify.");
    }

    private static SpotifyLink? FromWebLink(Uri uri)
    {
        if (uri.Scheme is not ("https" or "http"))
            return null;

        // Skróconego linku nie da się rozwinąć bez internetu; przeglądarka sama przekaże go do Spotify.
        if (uri.Host.Equals("spotify.link", StringComparison.OrdinalIgnoreCase))
            return new SpotifyLink(uri.AbsoluteUri, "Otworzy skrócony link Spotify w przeglądarce.");
        if (!uri.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase))
            return null;

        // Adres może zawierać język lub nazwę właściciela: /intl-pl/track/ID, /user/NAZWA/playlist/ID.
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = segments.Length - 2; i >= 0; i--)
        {
            if (KindNames.ContainsKey(segments[i]))
            {
                var kind = segments[i].ToLowerInvariant();
                return new SpotifyLink($"spotify:{kind}:{segments[i + 1]}", Describe(kind));
            }
        }

        return new SpotifyLink("spotify:", "Otworzy aplikację Spotify.");
    }

    private static string Describe(string kind) =>
        KindNames.TryGetValue(kind, out var name) ? $"Otworzy {name} w Spotify." : "Otworzy aplikację Spotify.";
}
