using System.Windows;
using System.Windows.Media;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.Controls;

/// <summary>Napis wypełniający ramkę elementu.</summary>
public sealed class TextView : FrameworkElement
{
    // Całkiem przezroczyste miejsca okna system oddaje pulpitowi, więc klik między literami omijałby widget.
    private static readonly Brush HitTestBackdrop = BrushParser.Parse("#03000000", Colors.Black);

    private TextConfig? _config;
    private TextLayout? _layout;

    public void Update(TextConfig config)
    {
        if (config == _config)
            return;
        // Kopia, bo edytor zmienia ustawienia w miejscu.
        _config = config with { };
        _layout = new TextLayout(config);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        if (_layout is null || RenderSize is not { Width: > 0, Height: > 0 })
            return;
        context.DrawRectangle(HitTestBackdrop, null, new Rect(RenderSize));
        _layout.Draw(context, RenderSize);
    }
}
