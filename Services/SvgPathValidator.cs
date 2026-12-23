using System.Globalization;
using System.Text.RegularExpressions;

namespace Giorgio.Services;

/// <summary>
/// Sprawdza składnię atrybutu "d". Biblioteka SVG przy błędzie po cichu urywa ścieżkę,
/// a użytkownik powinien dowiedzieć się, co wpisał źle.
/// </summary>
public static partial class SvgPathValidator
{
    /// <returns>Opis pierwszego błędu albo null, gdy ścieżka jest poprawna.</returns>
    public static string? FindError(string pathData)
    {
        if (string.IsNullOrWhiteSpace(pathData))
            return "Wpisz ścieżkę SVG.";

        var position = SkipSeparators(pathData, 0, allowComma: false);
        if (pathData[position] is not ('M' or 'm'))
            return "Ścieżka musi zaczynać się od polecenia M lub m.";

        while (position < pathData.Length)
        {
            var command = pathData[position];
            var argumentCount = GetArgumentCount(command);
            if (argumentCount < 0)
                return $"Nieoczekiwany znak „{command}” na pozycji {position + 1}.";
            position++;

            var readCount = 0;
            while (true)
            {
                var next = SkipSeparators(pathData, position, allowComma: readCount > 0);
                var isArcFlag = char.ToUpperInvariant(command) == 'A' && readCount % 7 is 3 or 4;
                var length = argumentCount == 0 ? 0 : MatchArgument(pathData, next, isArcFlag);
                if (length == 0)
                {
                    // Przecinek musi rozdzielać liczby, nie może kończyć polecenia.
                    position = SkipSeparators(pathData, position, allowComma: false);
                    break;
                }

                position = next + length;
                readCount++;
            }

            if (argumentCount > 0 && (readCount == 0 || readCount % argumentCount != 0))
                return $"Polecenie {command} ma niewłaściwą liczbę wartości (pozycja {position + 1}).";
        }

        return null;
    }

    private static int GetArgumentCount(char command) => char.ToUpperInvariant(command) switch
    {
        'Z' => 0,
        'H' or 'V' => 1,
        'M' or 'L' or 'T' => 2,
        'S' or 'Q' => 4,
        'C' => 6,
        'A' => 7,
        _ => -1
    };

    private static int MatchArgument(string text, int position, bool isArcFlag)
    {
        // Flagi łuku to pojedyncze cyfry i mogą stać bez odstępu: „a1 1 0 01.5.5”.
        if (isArcFlag)
            return position < text.Length && text[position] is '0' or '1' ? 1 : 0;

        var match = NumberPattern().Match(text, position);
        return match.Success && double.TryParse(match.ValueSpan, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) ? match.Length : 0;
    }

    private static int SkipSeparators(string text, int position, bool allowComma)
    {
        while (position < text.Length && (text[position] is ' ' or '\t' or '\r' or '\n' or '\f'
                   || (allowComma && text[position] == ',')))
        {
            if (text[position] == ',')
                allowComma = false;
            position++;
        }

        return position;
    }

    [GeneratedRegex(@"\G[+-]?([0-9]+\.?[0-9]*|\.[0-9]+)([eE][+-]?[0-9]+)?")]
    private static partial Regex NumberPattern();
}
