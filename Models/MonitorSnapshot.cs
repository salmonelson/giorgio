namespace Giorgio.Models;

/// <summary>Stan monitora w chwili odczytu. Wymiary są w pikselach fizycznych.</summary>
public sealed record MonitorSnapshot
{
    /// <summary>Stabilny identyfikator (monitorDevicePath, awaryjnie nazwa urządzenia).</summary>
    public string MonitorId { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public PixelRect BoundsPx { get; init; }
    public PixelRect WorkingAreaPx { get; init; }
    public bool IsPrimary { get; init; }
    public double DpiScale { get; init; } = 1.0;
}
