using Giorgio.Models;

namespace Giorgio.Controls;

/// <summary>
/// Efekt rozłożony na składniki, które można płynnie zmieniać. Dzięki temu dowolny efekt przechodzi w dowolny inny.
/// </summary>
/// <param name="Blur">Promień rozmycia w DIP.</param>
/// <param name="Block">Bok kwadratu mozaiki w DIP.</param>
/// <param name="Frost">Krycie mlecznej warstwy i ziarna.</param>
/// <param name="Gloss">Krycie odbicia światła.</param>
public readonly record struct EffectLook(double Blur, double Block, double Frost, double Gloss)
{
    private const double MaxBlur = 58;
    private const double MinFrostBlur = 9;
    private const double MaxLiquidBlur = 14;
    private const double MinBlock = 3;
    private const double MaxBlock = 40;

    public bool IsNone => this == default;

    public static EffectLook Create(ImageEffect effect, double strength)
    {
        var block = MinBlock + strength * (MaxBlock - MinBlock);
        return effect switch
        {
            ImageEffect.Blur => new EffectLook(strength * MaxBlur, 0, 0, 0),
            ImageEffect.FrostedGlass => new EffectLook(MinFrostBlur + strength * (MaxBlur - MinFrostBlur), 0, 1, 0),
            ImageEffect.LiquidGlass => new EffectLook(strength * MaxLiquidBlur, 0, 0, Math.Min(1, strength * 1.5)),
            // Rozmycie przed mozaiką uśrednia kolor bloku.
            ImageEffect.Pixelate => new EffectLook(block * 0.8, block, 0, 0),
            _ => default
        };
    }

    public EffectLook MixWith(EffectLook other, double progress)
    {
        double Mix(double from, double to) => from + (to - from) * progress;
        return new EffectLook(
            Mix(Blur, other.Blur), Mix(Block, other.Block), Mix(Frost, other.Frost), Mix(Gloss, other.Gloss));
    }
}
