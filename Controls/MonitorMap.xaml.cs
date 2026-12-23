using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>
/// Proporcjonalna mapa ekranów z miniaturami widgetów. Miniatury można przeciągać także między ekranami,
/// a zaznaczoną przesuwać strzałkami.
/// </summary>
public partial class MonitorMap : UserControl
{
    private const double MapMargin = 20;
    private const double HiddenWidgetOpacity = 0.35;
    private const int LargeNudgePx = 10;
    private const double MinGridLineSpacing = 4;

    private static readonly Brush MonitorBrush = BrushParser.Parse("#FFCBD5E1", Colors.LightGray);
    private static readonly Brush WorkingAreaBrush = BrushParser.Parse("#FF475569", Colors.SlateGray);
    private static readonly Brush LabelBackBrush = BrushParser.Parse("#A6000000", Colors.Black);
    private static readonly Brush GridShadowBrush = BrushParser.Parse("#50000000", Colors.Black);
    private static readonly Brush GridBrush = BrushParser.Parse("#80FFFFFF", Colors.White);
    private static readonly Brush AccentBrush = BrushParser.Parse("#FFFFB300", Colors.Orange);
    private static readonly Brush BorderLineBrush = BrushParser.Parse("#FFC4C7C5", Colors.Gray);

    private readonly Dictionary<Guid, Thumbnail> _thumbnails = [];
    private LayoutManagerViewModel? _viewModel;
    private MapDrag? _drag;
    private double _scale = 1;
    private Point _origin;

    public MonitorMap()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => Rebuild();
        IsKeyboardFocusWithinChanged += (_, _) =>
            FocusBorder.BorderBrush = IsKeyboardFocusWithin ? AccentBrush : BorderLineBrush;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (_viewModel is null)
            return;

        var position = e.GetPosition(Surface);
        // Od końca, bo późniejsze miniatury są rysowane na wierzchu.
        var hit = _thumbnails.Values.LastOrDefault(thumbnail => thumbnail.Bounds.Contains(position));
        _viewModel.SelectWidget(hit?.Item.Id);
        if (hit is null)
            return;

        if (e.ClickCount == 2)
        {
            _viewModel.EditSelectedCommand.Execute(null);
        }
        else if (CaptureMouse())
        {
            _drag = new MapDrag(hit, position);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(Surface);
        if (_drag is not { } drag)
        {
            Cursor = _thumbnails.Values.Any(thumbnail => thumbnail.Bounds.Contains(position)) ? Cursors.SizeAll : Cursors.Arrow;
            return;
        }

        var offset = position - drag.Start;
        if (!drag.HasMoved && Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        drag.HasMoved = true;
        MoveDragged(drag, position, isFinished: false);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is not { } drag)
            return;

        // Najpierw koniec przeciągania: zapis położenia odświeża mapę, a ta w trakcie przeciągania się nie przerysowuje.
        _drag = null;
        ReleaseMouseCapture();
        if (drag.HasMoved)
            MoveDragged(drag, e.GetPosition(Surface), isFinished: true);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag is null)
            return;
        _drag = null;
        _viewModel?.CancelDrag();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_viewModel?.SelectedWidget is null)
            return;

        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? LargeNudgePx : 1;
        switch (e.Key)
        {
            case Key.Left:
                _viewModel.NudgeSelected(-step, 0);
                break;
            case Key.Right:
                _viewModel.NudgeSelected(step, 0);
                break;
            case Key.Up:
                _viewModel.NudgeSelected(0, -step);
                break;
            case Key.Down:
                _viewModel.NudgeSelected(0, step);
                break;
            case Key.Delete:
                _viewModel.RemoveSelectedCommand.Execute(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.MapChanged -= OnMapChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = e.NewValue as LayoutManagerViewModel;
        if (_viewModel is not null)
        {
            _viewModel.MapChanged += OnMapChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        Rebuild();
    }

    private void OnMapChanged(object? sender, EventArgs e) => Rebuild();

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LayoutManagerViewModel.SelectedWidget))
            UpdateSelection();
    }

    private void MoveDragged(MapDrag drag, Point position, bool isFinished)
    {
        var offset = position - drag.Start;
        var moved = _viewModel?.DragWidget(
            drag.Thumbnail.Item.Id, (int)Math.Round(offset.X / _scale), (int)Math.Round(offset.Y / _scale), isFinished);
        if (moved is { } target && !isFinished)
            drag.Thumbnail.Place(ToMap(target));
    }

    private void Rebuild()
    {
        if (_drag is not null)
            return;

        Surface.Children.Clear();
        _thumbnails.Clear();
        if (_viewModel is not { Monitors.Count: > 0 } viewModel || Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0)
            return;

        UpdateScale(viewModel.Monitors);
        for (var i = 0; i < viewModel.Monitors.Count; i++)
            AddMonitor(viewModel.Monitors[i], i + 1);

        foreach (var item in viewModel.MapItems)
        {
            var thumbnail = new Thumbnail(item);
            thumbnail.Place(ToMap(item.OuterRect));
            _thumbnails[item.Id] = thumbnail;
            Surface.Children.Add(thumbnail.Element);
        }

        UpdateSelection();
    }

    private void UpdateScale(IReadOnlyList<MonitorSnapshot> monitors)
    {
        var left = monitors.Min(monitor => monitor.BoundsPx.Left);
        var top = monitors.Min(monitor => monitor.BoundsPx.Top);
        var width = monitors.Max(monitor => monitor.BoundsPx.Right) - left;
        var height = monitors.Max(monitor => monitor.BoundsPx.Bottom) - top;

        _scale = Math.Max(0.001, Math.Min(
            (Surface.ActualWidth - 2 * MapMargin) / width, (Surface.ActualHeight - 2 * MapMargin) / height));
        _origin = new Point(
            (Surface.ActualWidth - width * _scale) / 2 - left * _scale,
            (Surface.ActualHeight - height * _scale) / 2 - top * _scale);
    }

    private void AddMonitor(MonitorSnapshot monitor, int number)
    {
        var workingArea = ToMap(monitor.WorkingAreaPx);
        if (_viewModel?.FindWallpaper(monitor.MonitorId) is { } wallpaper)
        {
            AddRectangle(ToMap(monitor.BoundsPx), new ImageBrush(wallpaper.Image));
            AddTaskbar(ToMap(monitor.BoundsPx), workingArea);
        }
        else
        {
            AddRectangle(ToMap(monitor.BoundsPx), MonitorBrush);
            AddRectangle(workingArea, WorkingAreaBrush);
        }

        if (_viewModel is { IsGridEnabled: true } viewModel)
            AddGrid(monitor, viewModel.GridSize * monitor.DpiScale);
        AddRectangle(ToMap(monitor.BoundsPx), fill: null, stroke: Brushes.White);

        var label = new TextBlock
        {
            Text = $"{number}. {monitor.FriendlyName}{(monitor.IsPrimary ? " (Główny)" : "")}\n" +
                   $"{monitor.BoundsPx.Width} × {monitor.BoundsPx.Height}, DPI {monitor.DpiScale * 100:0}%",
            Foreground = Brushes.White,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = Math.Max(0, workingArea.Width - 28)
        };
        // Ciemne tło, bo napis musi być czytelny na każdej tapecie.
        var plate = new Border { Child = label, Background = LabelBackBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 3, 6, 3) };
        Canvas.SetLeft(plate, workingArea.Left + 8);
        Canvas.SetTop(plate, workingArea.Top + 8);
        Surface.Children.Add(plate);
    }

    /// <summary>Przyciemnia pasek zadań i inne miejsca, w których widget nie może stanąć.</summary>
    private void AddTaskbar(Rect bounds, Rect workingArea)
    {
        var reserved = new CombinedGeometry(
            GeometryCombineMode.Exclude, new RectangleGeometry(bounds), new RectangleGeometry(workingArea));
        reserved.Freeze();
        Surface.Children.Add(new System.Windows.Shapes.Path { Data = reserved, Fill = LabelBackBrush });
    }

    private void AddGrid(MonitorSnapshot monitor, double gridPx)
    {
        // Na małej mapie gęsta siatka zlałaby się w jednolitą plamę, więc rysujemy wtedy co którąś linię.
        var step = Math.Ceiling(MinGridLineSpacing / (gridPx * _scale)) * gridPx;
        var area = monitor.WorkingAreaPx;
        var bounds = ToMap(area);
        var lines = new StreamGeometry();
        using (var context = lines.Open())
        {
            foreach (var x in SnapCalculator.GetLines(area.Width, step).Select(line => bounds.Left + line * _scale))
            {
                context.BeginFigure(new Point(x, bounds.Top), isFilled: false, isClosed: false);
                context.LineTo(new Point(x, bounds.Bottom), isStroked: true, isSmoothJoin: false);
            }

            foreach (var y in SnapCalculator.GetLines(area.Height, step).Select(line => bounds.Top + line * _scale))
            {
                context.BeginFigure(new Point(bounds.Left, y), isFilled: false, isClosed: false);
                context.LineTo(new Point(bounds.Right, y), isStroked: true, isSmoothJoin: false);
            }
        }

        lines.Freeze();
        // Jasna linia z ciemnym cieniem jest widoczna i na jasnej, i na ciemnej tapecie.
        Surface.Children.Add(new System.Windows.Shapes.Path { Data = lines, Stroke = GridShadowBrush, StrokeThickness = 1.5 });
        Surface.Children.Add(new System.Windows.Shapes.Path { Data = lines, Stroke = GridBrush, StrokeThickness = 0.5 });
    }

    private void AddRectangle(Rect rect, Brush? fill, Brush? stroke = null)
    {
        var rectangle = new System.Windows.Shapes.Rectangle
        {
            Width = rect.Width,
            Height = rect.Height,
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = 2
        };
        Canvas.SetLeft(rectangle, rect.Left);
        Canvas.SetTop(rectangle, rect.Top);
        Surface.Children.Add(rectangle);
    }

    private void UpdateSelection()
    {
        var selectedId = _viewModel?.SelectedWidget?.Id;
        foreach (var (id, thumbnail) in _thumbnails)
            thumbnail.SetSelected(id == selectedId);
    }

    private Rect ToMap(PixelRect rect) => new(
        _origin.X + rect.Left * _scale, _origin.Y + rect.Top * _scale, rect.Width * _scale, rect.Height * _scale);

    /// <summary>Pomniejszony, prawdziwy widok widgeta z ramką zaznaczenia.</summary>
    private sealed class Thumbnail
    {
        private readonly Border _frame;

        public Thumbnail(WidgetMapItem item)
        {
            Item = item;
            var view = new WidgetView
            {
                DataContext = item.ViewModel,
                Width = item.ViewModel.OuterWidthDip,
                Height = item.ViewModel.OuterHeightDip
            };
            _frame = new Border { BorderThickness = new Thickness(2) };
            var content = new Grid { IsHitTestVisible = false, Opacity = item.IsVisible ? 1 : HiddenWidgetOpacity };
            content.Children.Add(new Viewbox { Child = view, Stretch = Stretch.Fill });
            content.Children.Add(_frame);
            Element = content;
        }

        public WidgetMapItem Item { get; }
        public FrameworkElement Element { get; }
        public Rect Bounds { get; private set; }

        public void Place(Rect bounds)
        {
            Bounds = bounds;
            Element.Width = bounds.Width;
            Element.Height = bounds.Height;
            Canvas.SetLeft(Element, bounds.Left);
            Canvas.SetTop(Element, bounds.Top);
        }

        public void SetSelected(bool isSelected) => _frame.BorderBrush = isSelected ? AccentBrush : null;
    }

    private sealed class MapDrag(Thumbnail thumbnail, Point start)
    {
        public Thumbnail Thumbnail { get; } = thumbnail;
        public Point Start { get; } = start;
        public bool HasMoved { get; set; }
    }
}
