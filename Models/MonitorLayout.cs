namespace Giorgio.Models;

/// <summary>Kompletny układ ekranów. Monitory są posortowane: główny, potem od lewej do prawej.</summary>
/// <param name="Signature">
/// Klucz zestawu ekranów: tryb topologii i posortowane identyfikatory, także monitorów klonowanych.
/// </param>
public sealed record MonitorLayout(IReadOnlyList<MonitorSnapshot> Monitors, DisplayTopology Topology, string Signature)
{
    public static MonitorLayout Empty { get; } = new([], DisplayTopology.Unknown, "");

    public MonitorSnapshot? Primary => Monitors.FirstOrDefault(monitor => monitor.IsPrimary) ?? Monitors.FirstOrDefault();

    public MonitorSnapshot? FindById(string monitorId) =>
        Monitors.FirstOrDefault(monitor => string.Equals(monitor.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase));
}
