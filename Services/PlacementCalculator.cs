using Giorgio.Models;

namespace Giorgio.Services;

/// <param name="Monitor">Monitor, na którym widget ma być teraz widoczny; null = ukryty.</param>
/// <param name="IsOffline">Przypisany monitor jest odłączony. Zapisanego położenia nie wolno wtedy nadpisywać.</param>
public readonly record struct PlacementTarget(MonitorSnapshot? Monitor, bool IsOffline);

/// <summary>Przelicza położenia względne na piksele fizyczne i z powrotem. Same obliczenia, bez Win32.</summary>
public static class PlacementCalculator
{
    public static PlacementTarget ResolveTarget(
        WidgetPlacement placement, MonitorLayout layout, DisconnectedMonitorBehavior behavior)
    {
        var assigned = placement.MonitorId is { Length: > 0 } monitorId
            ? layout.FindById(monitorId)
            : layout.Monitors.ElementAtOrDefault(placement.FallbackMonitorIndex);
        if (assigned is not null)
            return new PlacementTarget(assigned, IsOffline: false);

        return new PlacementTarget(
            behavior == DisconnectedMonitorBehavior.MoveToPrimary ? layout.Primary : null, IsOffline: true);
    }

    /// <summary>Docelowy prostokąt treści. Razem z obramowaniem mieści się w obszarze roboczym monitora.</summary>
    /// <param name="borderDip">Grubość obramowania rysowanego na zewnątrz treści.</param>
    public static PixelRect ComputeRect(WidgetPlacement placement, MonitorSnapshot monitor, double borderDip = 0)
    {
        var area = monitor.WorkingAreaPx;
        var available = area.Inflate(-(int)Math.Round(borderDip * monitor.DpiScale));
        var scale = monitor.DpiScale;
        if (placement is { ScaleWithMonitorHeight: true, ReferenceWorkingAreaHeightDip: > 0 })
            scale *= area.Height / monitor.DpiScale / placement.ReferenceWorkingAreaHeightDip.Value;

        var width = placement.WidthDip * scale;
        var height = placement.HeightDip * scale;

        // Za duży widget pomniejszamy jednym współczynnikiem, żeby koło nie stało się elipsą.
        var shrink = Math.Min(1, Math.Min(available.Width / width, available.Height / height));
        var widthPx = Math.Max(1, (int)Math.Round(width * shrink));
        var heightPx = Math.Max(1, (int)Math.Round(height * shrink));

        // Punktem odniesienia jest lewy górny róg obramowania, więc zmiana rozmiaru go nie przesuwa.
        var left = (int)Math.Round(area.Left + placement.AnchorLeft * area.Width) + available.Left - area.Left;
        var top = (int)Math.Round(area.Top + placement.AnchorTop * area.Height) + available.Top - area.Top;
        return ClampToArea(new PixelRect(left, top, widthPx, heightPx), available);
    }

    /// <summary>Przesuwa prostokąt do wnętrza obszaru bez zmiany jego rozmiaru.</summary>
    public static PixelRect ClampToArea(PixelRect rect, PixelRect area) => rect with
    {
        Left = Math.Max(area.Left, Math.Min(rect.Left, area.Right - rect.Width)),
        Top = Math.Max(area.Top, Math.Min(rect.Top, area.Bottom - rect.Height))
    };

    /// <summary>
    /// Zapisuje nowe położenie lewego górnego rogu widgeta razem z obramowaniem (piksele fizyczne pulpitu).
    /// Rozmiar w DIP pozostaje bez zmian.
    /// </summary>
    public static void AssignPosition(WidgetPlacement placement, int left, int top, MonitorSnapshot monitor, MonitorLayout layout)
    {
        var area = monitor.WorkingAreaPx;
        placement.MonitorId = monitor.MonitorId;
        placement.FallbackMonitorIndex = Math.Max(0, layout.Monitors.ToList().IndexOf(monitor));
        placement.AnchorLeft = Math.Clamp((left - area.Left) / (double)area.Width, 0, 1);
        placement.AnchorTop = Math.Clamp((top - area.Top) / (double)area.Height, 0, 1);
    }

    /// <summary>Monitor zawierający punkt, a gdy takiego nie ma – najbliższy.</summary>
    public static MonitorSnapshot? FindMonitor(double x, double y, MonitorLayout layout)
    {
        return layout.Monitors.MinBy(monitor =>
        {
            var bounds = monitor.BoundsPx;
            var dx = Math.Max(0, Math.Max(bounds.Left - x, x - bounds.Right));
            var dy = Math.Max(0, Math.Max(bounds.Top - y, y - bounds.Bottom));
            return dx * dx + dy * dy;
        });
    }
}
