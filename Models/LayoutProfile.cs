namespace Giorgio.Models;

/// <summary>Samodzielny zestaw widgetów razem z ich rozmieszczeniem.</summary>
public sealed class LayoutProfile
{
    public const double MinGridSizeDip = 10;
    public const double MaxGridSizeDip = 200;
    public const double DefaultGridSizeDip = 40;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Domyślny";

    /// <summary>Siatka na mapie i na pulpicie oraz przyciąganie do niej.</summary>
    public bool IsGridEnabled { get; set; } = true;
    public double GridSizeDip { get; set; } = DefaultGridSizeDip;

    /// <summary>Posortowane MonitorId + topologia. Null = profil niepowiązany z zestawem ekranów.</summary>
    public string? MonitorSignature { get; set; }

    /// <summary>Spośród profili dla tych samych ekranów automatycznie wybierany jest ostatnio używany.</summary>
    public DateTime LastUsedUtc { get; set; }

    /// <summary>Ostatnio znane monitory; pozwalają nazwać ekran, który jest odłączony.</summary>
    public List<MonitorSnapshot> KnownMonitors { get; set; } = [];
    public List<WidgetDefinition> Widgets { get; set; } = [];
    public List<WidgetPlacement> Placements { get; set; } = [];

    /// <summary>
    /// Zastępuje zawartość kopiami podanych widgetów. Kopie dostają nowe identyfikatory,
    /// więc zmiana w jednym profilu nigdy nie wpływa na drugi.
    /// </summary>
    public void CopyWidgetsFrom(IEnumerable<WidgetDefinition> widgets, IReadOnlyCollection<WidgetPlacement> placements)
    {
        Widgets = [];
        Placements = [];
        foreach (var source in widgets)
        {
            var copy = source.Clone();
            copy.Id = Guid.NewGuid();
            Widgets.Add(copy);
            if (placements.FirstOrDefault(placement => placement.WidgetId == source.Id)?.Clone() is not { } placement)
                continue;
            placement.WidgetId = copy.Id;
            Placements.Add(placement);
        }
    }
}
