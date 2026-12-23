using System.IO.Packaging;
using System.Windows;
using System.Windows.Media;

namespace Giorgio.Services;

/// <summary>Czcionka na liście wyboru. Jej nazwa jest zapisywana w konfiguracji.</summary>
public sealed record FontOption(string Name, FontFamily Family);

/// <summary>Czcionki dołączone do aplikacji i zainstalowane w systemie.</summary>
public static class FontCatalog
{
    private const string FallbackName = "Segoe UI";
    private static readonly Uri ResourceRoot = new($"{PackUriHelper.UriSchemePack}://application:,,,/Giorgio;component/");

    /// <summary>
    /// Katalogi w Assets\Fonts, w kolejności na liście. Każda rodzina ma własny, więc użycie jednej nie wczytuje pozostałych.
    /// </summary>
    private static readonly IReadOnlyList<FontOption> Bundled =
    [
        CreateBundled("DSEG7 Classic", "DSEG7Classic"),
        CreateBundled("Bebas Neue", "BebasNeue"),
        CreateBundled("Poppins", "Poppins"),
        CreateBundled("Titillium Web", "TitilliumWeb"),
        CreateBundled("Audiowide", "Audiowide"),
        CreateBundled("Righteous", "Righteous"),
        CreateBundled("Share Tech Mono", "ShareTechMono"),
        CreateBundled("VT323", "VT323"),
        CreateBundled("Press Start 2P", "PressStart2P"),
        CreateBundled("Major Mono Display", "MajorMonoDisplay"),
        CreateBundled("Rubik Mono One", "RubikMonoOne"),
        CreateBundled("Black Ops One", "BlackOpsOne"),
        CreateBundled("Bungee", "Bungee"),
        CreateBundled("Alfa Slab One", "AlfaSlabOne"),
        CreateBundled("Abril Fatface", "AbrilFatface"),
        CreateBundled("Limelight", "Limelight"),
        CreateBundled("Monoton", "Monoton"),
        CreateBundled("Codystar", "Codystar"),
        CreateBundled("Poiret One", "PoiretOne"),
        CreateBundled("Gruppo", "Gruppo"),
        CreateBundled("Amatic SC", "AmaticSC"),
        CreateBundled("Kaushan Script", "KaushanScript"),
        CreateBundled("Pacifico", "Pacifico"),
        CreateBundled("Bangers", "Bangers")
    ];

    private static readonly Lazy<IReadOnlyList<FontOption>> AllOptions = new(() =>
    [
        .. Bundled,
        .. Fonts.SystemFontFamilies
            .Where(family => !Bundled.Any(bundled => IsNamed(bundled, family.Source)))
            .OrderBy(family => family.Source, StringComparer.CurrentCultureIgnoreCase)
            .Select(family => new FontOption(family.Source, family))
    ]);

    /// <summary>Najpierw czcionki dołączone, potem systemowe alfabetycznie.</summary>
    public static IReadOnlyList<FontOption> Options => AllOptions.Value;

    /// <summary>Nieznaną nazwę, na przykład z innego komputera, zastępuje domyślna czcionka systemu.</summary>
    public static FontFamily Find(string? name) => string.IsNullOrWhiteSpace(name)
        ? new FontFamily(FallbackName)
        : Bundled.FirstOrDefault(bundled => IsNamed(bundled, name))?.Family ?? new FontFamily(name);

    /// <summary>
    /// Odmiana o grubości najbliższej podanej. Bierzemy tylko te, które czcionka naprawdę ma,
    /// bo sztuczne pogrubienie zniekształca ozdobne cyfry.
    /// </summary>
    public static Typeface FindTypeface(string? name, int weight)
    {
        var family = Find(name);
        return GetUprightFaces(family)
            .OrderBy(face => Math.Abs(face.Weight.ToOpenTypeWeight() - weight))
            .ThenByDescending(face => face.Weight.ToOpenTypeWeight())
            .FirstOrDefault() ?? new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    /// <returns>Grubości dostępne w czcionce, rosnąco.</returns>
    public static IReadOnlyList<int> GetWeights(string? name) =>
        [.. GetUprightFaces(Find(name)).Select(face => face.Weight.ToOpenTypeWeight()).Distinct().Order()];

    private static IReadOnlyList<Typeface> GetUprightFaces(FontFamily family)
    {
        List<Typeface> faces = [.. family.GetTypefaces()
            .Where(face => face is { IsBoldSimulated: false, IsObliqueSimulated: false } && face.Style == FontStyles.Normal)];
        // Niektóre rodziny istnieją tylko w wersji wąskiej lub szerokiej.
        var regular = faces.FindAll(face => face.Stretch == FontStretches.Normal);
        return regular.Count > 0 ? regular : faces;
    }

    private static FontOption CreateBundled(string name, string folder) =>
        new(name, new FontFamily(ResourceRoot, $"./Assets/Fonts/{folder}/#{name}"));

    private static bool IsNamed(FontOption option, string name) => option.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}
