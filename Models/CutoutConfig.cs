namespace Giorgio.Models;

/// <summary>Obrazek z przezroczystością, który jest całym widgetem.</summary>
public sealed class CutoutConfig
{
    /// <summary>Nazwa pliku w katalogu assets\images (bez ścieżki).</summary>
    public string? ImageFileName { get; set; }
    public bool FlipHorizontal { get; set; }
}
