using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Zegar wypełniający całą swoją ramkę.</summary>
public sealed class ClockView : FrameworkElement
{
    public ClockView() => DataContextChanged += OnDataContextChanged;

    protected override void OnRender(DrawingContext context)
    {
        if (DataContext is ClockContentViewModel clock && RenderSize is { Width: > 0, Height: > 0 })
            clock.Face.Draw(context, RenderSize, clock.Time);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Słabe powiązanie: miniatury na mapie znikają bez jawnego odpinania, a zegar żyje dłużej od nich.
        if (e.OldValue is ClockContentViewModel previous)
            PropertyChangedEventManager.RemoveHandler(previous, OnTimeChanged, nameof(ClockContentViewModel.Time));
        if (e.NewValue is ClockContentViewModel current)
            PropertyChangedEventManager.AddHandler(current, OnTimeChanged, nameof(ClockContentViewModel.Time));
        InvalidateVisual();
    }

    private void OnTimeChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();
}
