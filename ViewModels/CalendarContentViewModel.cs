using System.Globalization;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <param name="Dots">Po jednym elemencie na każdą kropkę pod cyfrą.</param>
public sealed record CalendarDay(DateOnly Date, bool IsInMonth, bool IsToday, bool IsWeekend, IReadOnlyList<int> Dots)
{
    public int Number => Date.Day;
    public bool HasEvents => Dots.Count > 0;
}

/// <summary>Widok miesiąca ze wspólnego kalendarza.</summary>
public sealed partial class CalendarContentViewModel : ObservableObject, IDisposable
{
    /// <summary>Tyle kropek mieści się pod cyfrą.</summary>
    private const int MaxDots = 5;

    private readonly CalendarStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private DateOnly _today;
    private DateOnly _month;

    public CalendarContentViewModel(WidgetDefinition widget, CalendarStore store)
    {
        _store = store;
        Foreground = BrushParser.Parse(widget.TextColor, System.Windows.Media.Colors.White);
        Colors = ContentColors.CreateBrushes(widget);
        FontFamily = FontCatalog.Find(widget.FontFamily);
        PanelBackground = CreatePanelBackground(widget, Foreground.Color);
        _today = DateOnly.FromDateTime(DateTime.Now);
        _month = _today.AddDays(1 - _today.Day);

        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        DayNames = [.. Enumerable.Range(0, 7).Select(i => format.GetShortestDayName((DayOfWeek)(((int)format.FirstDayOfWeek + i) % 7)))];

        Update();
        _store.Changed += OnStoreChanged;
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
    }

    public SolidColorBrush Foreground { get; }

    /// <summary>Tło panelu dnia. Zawsze kryjące, bo panel zasłania cyfry.</summary>
    public Brush PanelBackground { get; }
    public IReadOnlyDictionary<ContentColor, Brush> Colors { get; }
    public FontFamily FontFamily { get; }
    public IReadOnlyList<string> DayNames { get; }

    [ObservableProperty]
    public partial string MonthTitle { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CalendarDay> Days { get; private set; } = [];

    public CalendarDayViewModel OpenDay(DateOnly date) => new(this, _store, date);

    public void Dispose()
    {
        _timer.Stop();
        _store.Changed -= OnStoreChanged;
    }

    [RelayCommand]
    private void ShowPreviousMonth() => ShowMonth(-1);

    [RelayCommand]
    private void ShowNextMonth() => ShowMonth(1);

    [RelayCommand]
    private void ShowToday()
    {
        _month = _today.AddDays(1 - _today.Day);
        Update();
    }

    private void ShowMonth(int offset)
    {
        var month = _month.Year * 12 + _month.Month - 1 + offset;
        // Siatka zahacza o sąsiednie miesiące, więc nie dochodzimy do samych granic kalendarza.
        if (month / 12 is < 2 or > 9997)
            return;
        _month = new DateOnly(month / 12, month % 12 + 1, 1);
        Update();
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Update();

    /// <summary>O północy (lub po obudzeniu komputera) przechodzi na nowy dzień.</summary>
    private void OnTick()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today == _today)
            return;

        var showedCurrentMonth = _month.Year == _today.Year && _month.Month == _today.Month;
        _today = today;
        if (showedCurrentMonth)
            _month = today.AddDays(1 - today.Day);
        Update();
    }

    private void Update()
    {
        var culture = CultureInfo.CurrentCulture;
        var title = _month.ToString("MMMM yyyy", culture);
        MonthTitle = char.ToUpper(title[0], culture) + title[1..];

        var leadingDays = ((int)_month.DayOfWeek - (int)culture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
        var first = _month.AddDays(-leadingDays);
        // Tylko tygodnie, w których jest choć jeden dzień tego miesiąca.
        var dayCount = (leadingDays + DateTime.DaysInMonth(_month.Year, _month.Month) + 6) / 7 * 7;
        var occurrences = CalendarSchedule.GetOccurrences(_store.Events, first, first.AddDays(dayCount - 1));
        Days = [.. Enumerable.Range(0, dayCount).Select(i =>
        {
            var date = first.AddDays(i);
            var count = occurrences.Count(occurrence => occurrence.Start <= date && occurrence.End >= date);
            return new CalendarDay(
                date, date.Month == _month.Month, date == _today, date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
                [.. Enumerable.Range(0, Math.Min(count, MaxDots))]);
        })];
    }

    private static SolidColorBrush CreatePanelBackground(WidgetDefinition widget, Color text)
    {
        const double tint = 0.06; // Lekki odcień tekstu odróżnia panel od tła widgeta.
        // Pod przezroczystym widgetem jest nieznana tapeta, więc tło wynika wtedy z samego koloru tekstu.
        var color = widget.HasBackgroundColor ? BrushParser.Parse(widget.BackgroundColor, System.Windows.Media.Colors.Black).Color
            : PaletteExtractor.IsLight(text) ? Color.FromRgb(0x1E, 0x22, 0x2B) : Color.FromRgb(0xF7, 0xF7, 0xF8);
        byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * tint);
        var brush = new SolidColorBrush(PaletteExtractor.AdaptToText(
            Color.FromRgb(Mix(color.R, text.R), Mix(color.G, text.G), Mix(color.B, text.B)), text));
        brush.Freeze();
        return brush;
    }
}
