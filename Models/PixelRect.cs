using System.Text.Json.Serialization;

namespace Giorgio.Models;

/// <summary>Prostokąt w pikselach fizycznych wirtualnego pulpitu.</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    [JsonIgnore]
    public int Right => Left + Width;

    [JsonIgnore]
    public int Bottom => Top + Height;

    [JsonIgnore]
    public double CenterX => Left + Width / 2.0;

    [JsonIgnore]
    public double CenterY => Top + Height / 2.0;

    /// <summary>Powiększa prostokąt o podaną wartość z każdej strony; środek pozostaje w miejscu.</summary>
    public PixelRect Inflate(int amount) =>
        new(Left - amount, Top - amount, Width + 2 * amount, Height + 2 * amount);
}
