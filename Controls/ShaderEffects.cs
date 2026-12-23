using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Giorgio.Controls;

/// <summary>Mozaika z kwadratowych bloków.</summary>
public sealed class PixelateEffect : ShaderEffect
{
    private static readonly PixelShader Shader = ShaderLoader.Load("Pixelate");

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty(nameof(Input), typeof(PixelateEffect), 0);

    public static readonly DependencyProperty BlocksProperty = DependencyProperty.Register(
        nameof(Blocks), typeof(Point), typeof(PixelateEffect), new UIPropertyMetadata(new Point(10, 10), PixelShaderConstantCallback(0)));

    public static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        nameof(Phase), typeof(Point), typeof(PixelateEffect), new UIPropertyMetadata(default(Point), PixelShaderConstantCallback(1)));

    public static readonly DependencyProperty OpaqueProperty = DependencyProperty.Register(
        nameof(Opaque), typeof(double), typeof(PixelateEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(2)));

    public PixelateEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(BlocksProperty);
        UpdateShaderValue(PhaseProperty);
        UpdateShaderValue(OpaqueProperty);
    }

    public Brush Input
    {
        get => (Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    /// <summary>Liczba bloków w poziomie i w pionie; może być ułamkowa.</summary>
    public Point Blocks
    {
        get => (Point)GetValue(BlocksProperty);
        set => SetValue(BlocksProperty, value);
    }

    /// <summary>Przesunięcie siatki bloków, jako ułamek bloku.</summary>
    public Point Phase
    {
        get => (Point)GetValue(PhaseProperty);
        set => SetValue(PhaseProperty, value);
    }

    /// <summary>1, gdy obraz jest nieprzezroczysty i brzegom trzeba przywrócić kolor po rozmyciu; w przeciwnym razie 0.</summary>
    public double Opaque
    {
        get => (double)GetValue(OpaqueProperty);
        set => SetValue(OpaqueProperty, value);
    }
}

/// <summary>Przywraca kolor brzegom rozmytego obrazu, który był nieprzezroczysty.</summary>
public sealed class UnfadeEffect : ShaderEffect
{
    private static readonly PixelShader Shader = ShaderLoader.Load("Unfade");

    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty(nameof(Input), typeof(UnfadeEffect), 0);

    public UnfadeEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
    }

    public Brush Input
    {
        get => (Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }
}

internal static class ShaderLoader
{
    /// <summary>Shadery ps_2_0 działają też bez akceleracji grafiki, np. przez pulpit zdalny.</summary>
    public static PixelShader Load(string name)
    {
        var shader = new PixelShader { UriSource = new Uri($"pack://application:,,,/Giorgio;component/Assets/Effects/{name}.ps") };
        shader.Freeze();
        return shader;
    }
}
