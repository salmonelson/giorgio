using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Miesiąc, z którego dni wysuwa się panel z wydarzeniami.</summary>
public partial class CalendarView : UserControl
{
    private const double PanelMargin = 5;
    private const double PanelGap = 2;
    private const double PanelRadius = 10;

    /// <summary>Rozmiar kalendarza, przy którym panel ma swoją zaprojektowaną wielkość.</summary>
    private static readonly Size DesignSize = new(320, 280);

    /// <summary>Tyle miejsca panel potrzebuje, żeby formularz zmieścił się bez przewijania.</summary>
    private static readonly Size ComfortableSize = new(210, 170);

    private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(320);
    private static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(180);

    // Bez tych opóźnień panel migałby przy przejeżdżaniu myszą przez kalendarz i na granicy z dniem.
    private readonly DispatcherTimer _openTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly DispatcherTimer _closeTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    private CalendarContentViewModel? _calendar;
    private CalendarDayViewModel? _day;
    private Button? _hoveredCell;
    private Rect _cellBounds;
    private string? _openedMonth;

    public CalendarView()
    {
        InitializeComponent();
        _openTimer.Tick += (_, _) =>
        {
            _openTimer.Stop();
            if (_hoveredCell is { DataContext: CalendarDay { HasEvents: true } day } cell && !IsFormOpen && day.Date != _day?.Date)
                Open(cell, day.Date, isAdding: false);
        };
        _closeTimer.Tick += (_, _) =>
        {
            if (!IsFormOpen && !IsMouseNearDay())
                Close();
            else
                _closeTimer.Stop();
        };
        DayPanel.Abandoned += (_, _) => Close();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => Close(isAnimated: false);
        Unloaded += (_, _) => Close(isAnimated: false);
    }

    private bool IsFormOpen => _day is { IsForm: true };

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateCloseTimer();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        UpdateCloseTimer();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Close(isAnimated: false);
        // Słabe powiązanie: miniatury na mapie znikają bez jawnego odpinania, a widget żyje dłużej od nich.
        if (_calendar is not null)
            PropertyChangedEventManager.RemoveHandler(_calendar, OnDaysChanged, nameof(CalendarContentViewModel.Days));
        _calendar = e.NewValue as CalendarContentViewModel;
        if (_calendar is not null)
            PropertyChangedEventManager.AddHandler(_calendar, OnDaysChanged, nameof(CalendarContentViewModel.Days));
    }

    private void OnDaysChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Przyciski dni powstały od nowa.
        _hoveredCell = null;
        if (_day is null)
            return;
        if (_calendar?.MonthTitle != _openedMonth)
            Close(isAnimated: false);
        else
            _day.Refresh();
    }

    private void OnDayEnter(object sender, MouseEventArgs e)
    {
        _hoveredCell = (Button)sender;
        _openTimer.Stop();
        _openTimer.Start();
    }

    private void OnDayLeave(object sender, MouseEventArgs e)
    {
        if (_hoveredCell == sender)
            _hoveredCell = null;
    }

    private void OnDayClick(object sender, RoutedEventArgs e)
    {
        var cell = (Button)sender;
        if (cell.DataContext is CalendarDay day)
            Open(cell, day.Date, isAdding: true);
    }

    private void OnDayCloseRequested(object? sender, EventArgs e) => Close();

    private void OnDayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Po zapisaniu klawiszem Enter mysz może być daleko i nic innego nie zamknęłoby panelu.
        if (e.PropertyName == nameof(CalendarDayViewModel.IsForm))
            UpdateCloseTimer();
    }

    private void UpdateCloseTimer()
    {
        if (_day is null || IsFormOpen || IsMouseNearDay())
            _closeTimer.Stop();
        else if (!_closeTimer.IsEnabled)
            _closeTimer.Start();
    }

    private bool IsMouseNearDay() => IsMouseOver && (DayPanel.IsMouseOver || _cellBounds.Contains(Mouse.GetPosition(this)));

    private void Open(Button cell, DateOnly date, bool isAdding)
    {
        if (_calendar is null)
            return;
        _openTimer.Stop();
        _closeTimer.Stop();
        var previous = _day;
        if (previous?.Date == date)
        {
            // Panel tego dnia już jest; kliknięcie zmienia tylko listę w formularz.
            if (isAdding && !previous.IsForm)
                previous.BeginAdd(null);
            DayPanel.FocusForm();
            return;
        }

        Detach();
        _day = _calendar.OpenDay(date);
        _openedMonth = _calendar.MonthTitle;
        if (isAdding)
            _day.BeginAdd(previous);
        _day.CloseRequested += OnDayCloseRequested;
        _day.PropertyChanged += OnDayPropertyChanged;

        _cellBounds = cell.TransformToAncestor(this).TransformBounds(new Rect(cell.RenderSize));
        var scale = Math.Max(0.5, Math.Min(ActualWidth / DesignSize.Width, ActualHeight / DesignSize.Height));
        var area = FindPanelArea(scale);
        Place(DayOutline, _cellBounds);
        DayOutline.Visibility = Visibility.Visible;
        Place(DayPanel, area);
        DayPanel.Visibility = Visibility.Visible;
        DayPanel.Show(_day, scale);
        AnimateReveal(GetClosedClip(area), new Rect(area.Size), OpenDuration, EasingMode.EaseOut, null);
        // Przezroczystość mogła zostać z przerwanego zamykania.
        DayPanel.BeginAnimation(OpacityProperty, null);
        DayPanel.FocusForm();
    }

    private void Close(bool isAnimated = true)
    {
        _openTimer.Stop();
        _closeTimer.Stop();
        if (_day is null)
            return;
        Detach();
        DayPanel.ReleaseKeyboard(returnFocus: true);
        DayOutline.Visibility = Visibility.Collapsed;
        if (!isAnimated)
        {
            Hide();
            return;
        }

        var area = new Rect(Canvas.GetLeft(DayPanel), Canvas.GetTop(DayPanel), DayPanel.Width, DayPanel.Height);
        DayPanel.IsHitTestVisible = false;
        DayPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, CloseDuration));
        AnimateReveal(null, GetClosedClip(area), CloseDuration, EasingMode.EaseIn, () =>
        {
            // W trakcie zamykania mógł się otworzyć inny dzień.
            if (_day is null)
                Hide();
        });
    }

    private void Hide()
    {
        DayPanel.Visibility = Visibility.Collapsed;
        DayPanel.DataContext = null;
    }

    private void Detach()
    {
        if (_day is null)
            return;
        _day.CloseRequested -= OnDayCloseRequested;
        _day.PropertyChanged -= OnDayPropertyChanged;
        _day = null;
    }

    /// <summary>Największa część okna obok dnia: nad nim, pod nim, z lewej albo z prawej.</summary>
    private Rect FindPanelArea(double scale)
    {
        var all = new Rect(RenderSize);
        all.Inflate(-Math.Min(PanelMargin, all.Width / 4), -Math.Min(PanelMargin, all.Height / 4));
        var cell = _cellBounds;
        cell.Inflate(PanelGap, PanelGap);
        Rect Create(double left, double top, double right, double bottom) =>
            new(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        // Najpierw liczy się, czy zmieści się formularz, a dopiero potem sama powierzchnia.
        double GetComfort(Rect area) => Math.Min(1, Math.Min(
            area.Width / (ComfortableSize.Width * scale), area.Height / (ComfortableSize.Height * scale)));
        return new[]
        {
            Create(all.Left, cell.Bottom, all.Right, all.Bottom),
            Create(all.Left, all.Top, all.Right, cell.Top),
            Create(cell.Right, all.Top, all.Right, all.Bottom),
            Create(all.Left, all.Top, cell.Left, all.Bottom)
        }.OrderByDescending(GetComfort).ThenByDescending(area => area.Width * area.Height).First();
    }

    /// <summary>Krawędź panelu przylegająca do dnia, z której panel się wysuwa; we współrzędnych panelu.</summary>
    private Rect GetClosedClip(Rect area) => new(
        new Point(Math.Clamp(_cellBounds.Left, area.Left, area.Right) - area.Left, Math.Clamp(_cellBounds.Top, area.Top, area.Bottom) - area.Top),
        new Point(Math.Clamp(_cellBounds.Right, area.Left, area.Right) - area.Left, Math.Clamp(_cellBounds.Bottom, area.Top, area.Bottom) - area.Top));

    /// <param name="from">Null: od miejsca, w którym zatrzymała się poprzednia animacja.</param>
    private void AnimateReveal(Rect? from, Rect to, TimeSpan duration, EasingMode easing, Action? completed)
    {
        var clip = new RectangleGeometry(from ?? (DayPanel.Clip as RectangleGeometry)?.Rect ?? new Rect(DayPanel.RenderSize), PanelRadius, PanelRadius);
        DayPanel.Clip = clip;
        var animation = new RectAnimation(to, duration) { EasingFunction = new QuinticEase { EasingMode = easing } };
        if (completed is not null)
            animation.Completed += (_, _) => completed();
        clip.BeginAnimation(RectangleGeometry.RectProperty, animation);
    }

    private static void Place(FrameworkElement element, Rect bounds)
    {
        Canvas.SetLeft(element, bounds.Left);
        Canvas.SetTop(element, bounds.Top);
        element.Width = bounds.Width;
        element.Height = bounds.Height;
    }
}
