using System.Windows;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>
/// Ile miejsca zajmują ozdoby dookoła kształtu. Rozmiar widgeta dotyczy samej treści,
/// a obramowanie i cień powiększają okno na zewnątrz.
/// </summary>
public static class WidgetMetrics
{
    private const double MaxBorderDip = 200;
    private const double MaxOverflowDip = 1000;
    private const double ShadowReachDip = 16;
    private const double HoverShadowReachDip = 26;

    public static double GetBorderDip(WidgetDefinition widget) =>
        widget.Type != WidgetType.Cutout && double.IsFinite(widget.Shape.BorderThickness) ? Math.Clamp(widget.Shape.BorderThickness, 0, MaxBorderDip) : 0;

    /// <summary>Obramowanie i miejsce na cień. Miejsce na cień po najechaniu jest stałe, żeby okno nie zmieniało rozmiaru.</summary>
    public static double GetOutsetDip(WidgetDefinition widget)
    {
        if (widget.Type == WidgetType.Cutout)
            return 0;
        var shadow = widget.HoverEffect == HoverEffect.Shadow ? HoverShadowReachDip
            : widget.Shape.HasShadow ? ShadowReachDip
            : 0;
        return GetBorderDip(widget) + shadow;
    }

    /// <summary>Prostokąt treści powiększony o samo obramowanie.</summary>
    public static PixelRect AddBorder(PixelRect content, WidgetDefinition widget, double dpiScale) =>
        content.Inflate((int)Math.Round(GetBorderDip(widget) * dpiScale));

    /// <summary>Jak daleko poza widget sięgają napisy, którym na to pozwolono, względem jego szerokości.</summary>
    /// <remarks>Napisy rosną razem z widgetem, a obramowanie i cień mają stałą grubość.</remarks>
    public static double GetOverflowRatio(WidgetDefinition widget)
    {
        if (widget.Type == WidgetType.Cutout)
            return 0;
        var size = new Size(widget.WidthDip, widget.HeightDip);
        var reach = 0.0;
        foreach (var element in widget.Elements)
        {
            if (element is not { Kind: ElementKind.Text, Text.CanOverflow: true, Frame: { } frame })
                continue;
            var bounds = Rect.Transform(new Rect(ElementLayout.ToRect(frame, size).Size), ElementLayout.GetMatrix(frame, size));
            var scale = widget.Animations
                .Where(animation => animation is { Kind: AnimationKind.ElementChange, Change: ElementChange.Scale } && animation.ElementId == element.Id)
                .Select(animation => animation.TargetScale).Append(1).Max();
            bounds.Inflate(bounds.Width * (scale - 1) / 2, bounds.Height * (scale - 1) / 2);
            reach = Math.Max(reach, Math.Max(
                Math.Max(-bounds.Left, bounds.Right - size.Width), Math.Max(-bounds.Top, bounds.Bottom - size.Height)));
        }

        return Math.Min(reach, MaxOverflowDip) / size.Width;
    }

    /// <summary>Prostokąt całego okna: treść, obramowanie, cień i wystające napisy.</summary>
    public static PixelRect AddOutset(PixelRect content, WidgetDefinition widget, double dpiScale) =>
        content.Inflate((int)Math.Round(GetOutsetDip(widget) * dpiScale + GetOverflowRatio(widget) * content.Width));
}
