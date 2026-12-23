using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>
/// Przezroczysta warstwa nad podglądem w edytorze. Pokazuje ramkę i uchwyty zaznaczonego elementu
/// albo punkty własnego kształtu i zamienia ruchy myszy na zmiany w modelu.
/// </summary>
public sealed class EditorOverlay : FrameworkElement
{
    private const double HandleSize = 9;
    private const double HandleReach = 9;
    private const double RotationDistance = 26;
    private const double SnapDistance = 6;
    private const double SegmentReach = 10;
    private const double RotationSnapDegrees = 3;
    private const double ZoomPerWheelNotch = 1.05;
    private const double DragThreshold = 3;

    private static readonly Brush AccentBrush = BrushParser.Parse("#FF1A73E8", Colors.Blue);
    private static readonly Pen AccentPen = CreatePen(AccentBrush, 1.5);
    private static readonly Pen HaloPen = CreatePen(BrushParser.Parse("#B0FFFFFF", Colors.White), 4);
    private static readonly Pen HoverPen = CreatePen(BrushParser.Parse("#A01A73E8", Colors.Blue), 1);

    /// <summary>Uchwyty: -1, 0, 1 oznaczają lewą lub górną krawędź, środek i prawą lub dolną krawędź.</summary>
    private static readonly (int X, int Y)[] Handles =
        [(-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0)];

    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(
        nameof(View), typeof(WidgetView), typeof(EditorOverlay));

    private WidgetEditorViewModel? _editor;
    private Action<Point>? _drag;
    private Point _pressPosition;
    private bool _hasDragged;
    private ElementItem? _clickCandidate;
    private ElementItem? _hovered;
    private Matrix _drawnMatrix;

    public EditorOverlay()
    {
        Focusable = true;
        FocusVisualStyle = null;
        DataContextChanged += OnDataContextChanged;
        // Rozmiar podglądu zmienia się razem z rozmiarem widgeta i okna.
        LayoutUpdated += (_, _) =>
        {
            if (IsVisible && GetWidgetMatrix() != _drawnMatrix)
                InvalidateVisual();
        };
    }

    /// <summary>Podgląd, nad którym leży ta warstwa.</summary>
    public WidgetView? View
    {
        get => (WidgetView?)GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    private ElementsEditorViewModel? Elements => _editor is { CanArrangeElements: true } editor ? editor.Elements : null;
    private NodeEditorViewModel? Path => _editor switch
    {
        { IsPathEditing: true } editor => editor.Path,
        { IsMotionEditing: true } editor => editor.Animations.Motion,
        _ => null
    };

    protected override void OnRender(DrawingContext context)
    {
        // Bez wypełnienia warstwa nie odbierałaby myszy.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        _drawnMatrix = GetWidgetMatrix();
        if (Path is { Path: { } path } pathEditor)
        {
            if (pathEditor is MotionEditorViewModel motion)
                DrawMotionEnds(context, _editor!.Elements, motion);
            DrawPath(context, path, pathEditor);
        }
        else if (Elements is { } elements)
            DrawSelection(context, elements);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        _pressPosition = e.GetPosition(this);
        _hasDragged = false;
        _clickCandidate = null;
        _drag = Path is { Path: not null } path ? PressPath(path, _pressPosition, e.ClickCount)
            : Elements is { } elements ? PressElement(elements, _pressPosition, e.ClickCount)
            : null;
        if (_drag is not null && !CaptureMouse())
            _drag = null;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        if (View is { } view)
            view.IsHovered = view.ShapeBounds.Contains(e.GetPosition(view));

        if (_drag is { } drag)
        {
            _hasDragged |= (position - _pressPosition).Length >= DragThreshold;
            if (_hasDragged)
                drag(position);
            return;
        }

        UpdateHover(position);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        // Samo kliknięcie wybiera element z wierzchu, nawet jeśli leży on nad zaznaczonym.
        if (!_hasDragged && _clickCandidate is { } candidate && Elements is { } elements)
            elements.SelectedItem = candidate;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag is not null && _hasDragged)
            Path?.Settle();
        _drag = null;
        _clickCandidate = null;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (View is { } view)
            view.IsHovered = false;
        _hovered = null;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Elements is not { HasSelection: true } elements)
            return;
        elements.ScaleSelected(Math.Pow(ZoomPerWheelNotch, e.Delta / (double)Mouse.MouseWheelDeltaForOneLine));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        var (x, y) = e.Key switch
        {
            Key.Left => (-step, 0),
            Key.Right => (step, 0),
            Key.Up => (0, -step),
            Key.Down => (0, step),
            _ => (0, 0)
        };

        if (Path is { SelectedNode: not null } path)
        {
            if (e.Key == Key.Delete)
                path.RemoveNodeCommand.Execute(null);
            else if ((x, y) != (0, 0))
                path.MoveSelectedBy(x, y);
            else
                return;
        }
        else if (Elements is { HasSelection: true } elements)
        {
            if (e.Key == Key.Delete && elements.RemoveCommand.CanExecute(null))
                elements.RemoveCommand.Execute(null);
            else if ((x, y) != (0, 0))
                elements.MoveSelectedBy(x, y);
            else
                return;
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Edytor i jego model znikają razem, więc nie trzeba niczego odpinać.
        if (e.NewValue is not WidgetEditorViewModel editor)
            return;
        _editor = editor;
        editor.Elements.Redrawn += (_, _) => InvalidateVisual();
        editor.Path.Redrawn += (_, _) => InvalidateVisual();
        editor.Path.PropertyChanged += (_, _) => InvalidateVisual();
        editor.Animations.Motion.Redrawn += (_, _) => InvalidateVisual();
        editor.Animations.Motion.PropertyChanged += (_, _) => InvalidateVisual();
        editor.Animations.PreviewRequested += (_, preview) => View?.PreviewAnimation(preview);
        editor.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(WidgetEditorViewModel.IsPathEditing) or nameof(WidgetEditorViewModel.IsMotionEditing) or nameof(WidgetEditorViewModel.IsCutout))
                InvalidateVisual();
        };
    }

    /// <returns>Przekształcenie współrzędnych treści widgeta (w DIP) na współrzędne tej warstwy.</returns>
    private Matrix GetWidgetMatrix()
    {
        if (_editor is null || View is not { ActualWidth: > 0 } view || FindCommonVisualAncestor(view) is null)
            return Matrix.Identity;
        var outset = _editor.Preview.GetOutset(view.ActualWidth);
        var matrix = GetMatrix(view);
        matrix.TranslatePrepend(outset, outset);
        return matrix;
    }

    private Matrix GetMatrix(WidgetView view)
    {
        // Skalowanie i przesunięcie; podgląd nie jest obracany.
        var transform = view.TransformToVisual(this);
        var origin = transform.Transform(default);
        var unit = transform.Transform(new Point(1, 1));
        return new Matrix(unit.X - origin.X, 0, 0, unit.Y - origin.Y, origin.X, origin.Y);
    }

    // --- Elementy ---

    private Matrix GetParentMatrix(ElementsEditorViewModel elements, ElementItem item) =>
        elements.GetParentMatrix(item) * GetWidgetMatrix();

    /// <returns>Przekształcenie współrzędnych wnętrza elementu na współrzędne tej warstwy.</returns>
    private Matrix GetItemMatrix(ElementsEditorViewModel elements, ElementItem item) =>
        ElementLayout.GetMatrix(elements.GetFrame(item), elements.GetParentSize(item)) * GetParentMatrix(elements, item);

    private static Size GetItemSize(ElementsEditorViewModel elements, ElementItem item) =>
        ElementLayout.ToRect(elements.GetFrame(item), elements.GetParentSize(item)).Size;

    private void DrawSelection(DrawingContext context, ElementsEditorViewModel elements)
    {
        if (_hovered is { } hovered && hovered != elements.SelectedItem && elements.Items.Contains(hovered))
            context.DrawGeometry(null, HoverPen, CreateOutline(elements, hovered));
        if (elements.SelectedItem is not { } item)
            return;

        var outline = CreateOutline(elements, item);
        context.DrawGeometry(null, HaloPen, outline);
        context.DrawGeometry(null, AccentPen, outline);

        var knob = GetRotationHandle(elements, item);
        var top = GetHandlePosition(elements, item, (0, -1));
        context.DrawLine(AccentPen, top, knob);
        context.DrawEllipse(Brushes.White, AccentPen, knob, HandleSize / 2, HandleSize / 2);
        foreach (var handle in Handles)
            DrawSquare(context, GetHandlePosition(elements, item, handle), Brushes.White);
    }

    private StreamGeometry CreateOutline(ElementsEditorViewModel elements, ElementItem item)
    {
        var matrix = GetItemMatrix(elements, item);
        var size = GetItemSize(elements, item);
        var outline = new StreamGeometry();
        using (var context = outline.Open())
        {
            context.BeginFigure(matrix.Transform(default(Point)), isFilled: true, isClosed: true);
            context.PolyLineTo(
                [
                    matrix.Transform(new Point(size.Width, 0)), matrix.Transform(new Point(size.Width, size.Height)),
                    matrix.Transform(new Point(0, size.Height))
                ], isStroked: true, isSmoothJoin: false);
        }

        outline.Freeze();
        return outline;
    }

    private Point GetHandlePosition(ElementsEditorViewModel elements, ElementItem item, (int X, int Y) handle)
    {
        var size = GetItemSize(elements, item);
        return GetItemMatrix(elements, item).Transform(
            new Point(size.Width * (1 + handle.X) / 2, size.Height * (1 + handle.Y) / 2));
    }

    private Point GetRotationHandle(ElementsEditorViewModel elements, ElementItem item)
    {
        var top = GetHandlePosition(elements, item, (0, -1));
        var up = top - GetHandlePosition(elements, item, (0, 1));
        if (up.Length < 1e-6)
            return top;
        up.Normalize();
        return top + up * RotationDistance;
    }

    private Action<Point>? PressElement(ElementsEditorViewModel elements, Point position, int clickCount)
    {
        if (elements.SelectedItem is { } selected)
        {
            if ((position - GetRotationHandle(elements, selected)).Length <= HandleReach)
                return StartRotation(elements, selected);
            foreach (var handle in Handles)
            {
                if ((position - GetHandlePosition(elements, selected, handle)).Length <= HandleReach)
                    return StartResize(elements, selected, handle, position);
            }
        }

        // Części odtwarzacza są dostępne po dwukliku albo gdy któraś jest już zaznaczona.
        var hit = FindItem(elements, position, includeParts: clickCount == 2 || elements.IsPartSelected);
        if (elements.SelectedItem is { } current && clickCount == 1 && Contains(elements, current, position))
        {
            // Zaznaczony element daje się przeciągać także wtedy, gdy coś leży nad nim.
            _clickCandidate = hit;
            return StartMove(elements, current, position);
        }

        elements.SelectedItem = hit;
        return hit is null ? null : StartMove(elements, hit, position);
    }

    private ElementItem? FindItem(ElementsEditorViewModel elements, Point position, bool includeParts)
    {
        // Części są na liście za odtwarzaczem, a na ekranie nad nim.
        var part = includeParts
            ? elements.Items.LastOrDefault(item => item.Part is not null && elements.IsPartShown(item) && Contains(elements, item, position))
            : null;
        var element = elements.Items.FirstOrDefault(item => item.Part is null && Contains(elements, item, position));
        return part is not null && (element is null || element.Element == part.Element) ? part : element;
    }

    private bool Contains(ElementsEditorViewModel elements, ElementItem item, Point position)
    {
        var matrix = GetItemMatrix(elements, item);
        if (!matrix.HasInverse)
            return false;
        matrix.Invert();
        return new Rect(GetItemSize(elements, item)).Contains(matrix.Transform(position));
    }

    /// <summary>Przelicza położenie kursora na współrzędne rodzica elementu, zapamiętane na początku przeciągania.</summary>
    private Func<Point, Point>? CreateParentMapping(ElementsEditorViewModel elements, ElementItem item)
    {
        var matrix = GetParentMatrix(elements, item);
        if (!matrix.HasInverse)
            return null;
        matrix.Invert();
        return matrix.Transform;
    }

    private Action<Point>? StartMove(ElementsEditorViewModel elements, ElementItem item, Point start)
    {
        if (CreateParentMapping(elements, item) is not { } map)
            return null;
        var frame = elements.GetFrame(item);
        var parent = elements.GetParentSize(item);
        var origin = map(start);
        var reach = SnapDistance / Math.Max(1e-6, GetParentMatrix(elements, item).Transform(new Vector(1, 0)).Length);
        return position =>
        {
            var offset = map(position) - origin;
            var rect = ElementLayout.ToRect(frame, parent);
            rect.Offset(offset);
            if (frame.Rotation == 0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                rect.X = SnapToParent(rect.X, rect.Width, parent.Width, reach);
                rect.Y = SnapToParent(rect.Y, rect.Height, parent.Height, reach);
            }

            elements.SetFrame(item, frame with { X = rect.X / parent.Width, Y = rect.Y / parent.Height });
        };
    }

    /// <summary>Wyrównuje do krawędzi albo środka rodzica, jeśli któryś z nich jest blisko.</summary>
    private static double SnapToParent(double start, double length, double parentLength, double reach)
    {
        double[] targets = [0, (parentLength - length) / 2, parentLength - length];
        var nearest = targets.MinBy(target => Math.Abs(target - start));
        return Math.Abs(nearest - start) <= reach ? nearest : start;
    }

    private Action<Point>? StartResize(ElementsEditorViewModel elements, ElementItem item, (int X, int Y) handle, Point start)
    {
        if (CreateParentMapping(elements, item) is not { } map)
            return null;
        var frame = elements.GetFrame(item);
        var parent = elements.GetParentSize(item);
        var size = ElementLayout.ToRect(frame, parent).Size;
        var matrix = ElementLayout.GetMatrix(frame, parent);
        // Przeciwległy uchwyt pozostaje w miejscu.
        var anchor = matrix.Transform(new Point(size.Width * (1 - handle.X) / 2, size.Height * (1 - handle.Y) / 2));
        var grabOffset = matrix.Transform(new Point(size.Width * (1 + handle.X) / 2, size.Height * (1 + handle.Y) / 2)) - map(start);
        var toLocal = Matrix.Identity;
        toLocal.Rotate(-frame.Rotation);
        var toParent = Matrix.Identity;
        toParent.Rotate(frame.Rotation);
        var isCorner = handle is { X: not 0, Y: not 0 };

        return position =>
        {
            const double smallest = 4;
            var reach = toLocal.Transform(map(position) + grabOffset - anchor);
            var width = handle.X == 0 ? size.Width : Math.Max(smallest, reach.X * handle.X);
            var height = handle.Y == 0 ? size.Height : Math.Max(smallest, reach.Y * handle.Y);
            if (isCorner && ElementsEditorViewModel.KeepsAspect(item) != Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                var scale = Math.Max(width / size.Width, height / size.Height);
                (width, height) = (size.Width * scale, size.Height * scale);
            }

            var center = anchor + toParent.Transform(new Vector(handle.X * width / 2, handle.Y * height / 2));
            elements.SetFrame(item, ElementLayout.ToFrame(
                new Rect(center.X - width / 2, center.Y - height / 2, width, height), parent, frame.Rotation));
        };
    }

    private Action<Point>? StartRotation(ElementsEditorViewModel elements, ElementItem item)
    {
        if (CreateParentMapping(elements, item) is not { } map)
            return null;
        var frame = elements.GetFrame(item);
        var rect = ElementLayout.ToRect(frame, elements.GetParentSize(item));
        var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        return position =>
        {
            var direction = map(position) - center;
            if (direction.Length < 1e-6)
                return;
            var angle = Math.Atan2(direction.Y, direction.X) * 180 / Math.PI + 90;
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 15 : 90;
            var nearest = Math.Round(angle / step) * step;
            if (step == 15 || Math.Abs(angle - nearest) <= RotationSnapDegrees)
                angle = nearest;
            elements.SetFrame(item, frame with { Rotation = Math.Round(angle, 1) });
        };
    }

    // --- Punkty kształtu i ścieżki ruchu ---

    /// <summary>Rysuje ramkę elementu na początku i na końcu jego drogi.</summary>
    private void DrawMotionEnds(DrawingContext context, ElementsEditorViewModel elements, MotionEditorViewModel motion)
    {
        if (elements.Items.FirstOrDefault(item => item.Part is null && item.Element == motion.Element) is not { } item)
            return;
        var outline = CreateOutline(elements, item);
        context.DrawGeometry(null, HoverPen, outline);
        var figure = motion.Path!.Figures[0];
        var offset = GetWidgetMatrix().Transform(figure[^1].Position - figure[0].Position);
        context.PushTransform(new TranslateTransform(offset.X, offset.Y));
        context.DrawGeometry(null, HoverPen, outline);
        context.Pop();
    }

    private void DrawPath(DrawingContext context, EditablePath path, NodeEditorViewModel editor)
    {
        var selected = editor.SelectedNode;
        var matrix = GetWidgetMatrix();
        // Sparsowana geometria jest zamrożona, a przekształcenie trzeba nałożyć na kopię.
        var outline = Geometry.Parse(path.ToPathData()).Clone();
        outline.Transform = new MatrixTransform(matrix);
        context.DrawGeometry(null, HaloPen, outline);
        context.DrawGeometry(null, AccentPen, outline);

        foreach (var node in path.Nodes)
        {
            var center = matrix.Transform(node.Position);
            var fill = node == selected ? AccentBrush : Brushes.White;
            if (editor.IsFixed(node))
            {
                context.DrawEllipse(AccentBrush, HaloPen, center, HandleSize / 2, HandleSize / 2);
                continue;
            }

            if (node.IsSmooth)
                context.DrawEllipse(fill, AccentPen, center, HandleSize / 2, HandleSize / 2);
            else
                DrawSquare(context, center, fill);
        }

        if (selected is null)
            return;
        var position = matrix.Transform(selected.Position);
        foreach (var handle in new[] { selected.In, selected.Out }.OfType<Point>())
        {
            var end = matrix.Transform(handle);
            context.DrawLine(AccentPen, position, end);
            context.DrawEllipse(Brushes.White, AccentPen, end, HandleSize / 2 - 1, HandleSize / 2 - 1);
        }
    }

    private Action<Point>? PressPath(NodeEditorViewModel editor, Point position, int clickCount)
    {
        var matrix = GetWidgetMatrix();
        var inverse = matrix;
        if (!inverse.HasInverse)
            return null;
        inverse.Invert();
        // Linię ruchu można wyciągnąć poza widget, ale nie poza podgląd, bo nie dałoby się jej już złapać.
        Point Map(Point target) => inverse.Transform(editor.Path!.IsClosed ? target : new Point(
            Math.Clamp(target.X, HandleReach, Math.Max(HandleReach, ActualWidth - HandleReach)),
            Math.Clamp(target.Y, HandleReach, Math.Max(HandleReach, ActualHeight - HandleReach))));
        bool IsNear(Point? point) => point is { } value && (matrix.Transform(value) - position).Length <= HandleReach;

        if (editor.SelectedNode is { } selected)
        {
            // Uchwyt może leżeć na samym punkcie; wtedy przesuwamy punkt.
            var isOnNode = IsNear(selected.Position);
            if (!isOnNode && IsNear(selected.Out))
                return target => editor.MoveHandle(selected, isOut: true, Map(target));
            if (!isOnNode && IsNear(selected.In))
                return target => editor.MoveHandle(selected, isOut: false, Map(target));
        }

        var node = editor.Path!.Nodes.Where(candidate => IsNear(candidate.Position))
            .MinBy(candidate => (matrix.Transform(candidate.Position) - position).Length);
        if (node is null)
        {
            var hit = editor.Path.FindNearestSegment(inverse.Transform(position));
            var isOnOutline = hit is not null && hit.Distance * matrix.Transform(new Vector(1, 0)).Length <= SegmentReach;
            if (clickCount != 2 || !isOnOutline)
            {
                editor.SelectedNode = null;
                return null;
            }

            editor.InsertNode(hit!);
            node = editor.SelectedNode!;
        }
        else
        {
            editor.SelectedNode = node;
            if (clickCount == 2)
            {
                editor.ToggleSmoothCommand.Execute(null);
                return null;
            }
        }

        var offset = node.Position - inverse.Transform(position);
        return target => editor.MoveNode(node, Map(target) + offset);
    }

    // --- Wspólne ---

    private void UpdateHover(Point position)
    {
        if (Path is { Path: { } path } editor)
        {
            var matrix = GetWidgetMatrix();
            var points = path.Nodes.Select(node => (Point?)node.Position)
                .Concat([editor.SelectedNode?.In, editor.SelectedNode?.Out]).OfType<Point>();
            Cursor = points.Any(point => (matrix.Transform(point) - position).Length <= HandleReach) ? Cursors.Hand : Cursors.Arrow;
            return;
        }

        if (Elements is not { } elements)
        {
            Cursor = Cursors.Arrow;
            return;
        }

        if (elements.SelectedItem is { } selected)
        {
            if ((position - GetRotationHandle(elements, selected)).Length <= HandleReach)
            {
                Cursor = Cursors.Hand;
                return;
            }

            foreach (var handle in Handles)
            {
                var point = GetHandlePosition(elements, selected, handle);
                if ((position - point).Length > HandleReach)
                    continue;
                Cursor = GetResizeCursor(point - GetHandlePosition(elements, selected, (-handle.X, -handle.Y)));
                return;
            }
        }

        var hovered = FindItem(elements, position, elements.IsPartSelected);
        Cursor = hovered is null ? Cursors.Arrow : Cursors.SizeAll;
        if (hovered == _hovered)
            return;
        _hovered = hovered;
        InvalidateVisual();
    }

    /// <summary>Kursor zgodny z kierunkiem rozciągania, także dla obróconego elementu.</summary>
    private static Cursor GetResizeCursor(Vector direction)
    {
        var angle = (Math.Atan2(direction.Y, direction.X) * 180 / Math.PI + 360) % 180;
        return angle switch
        {
            < 22.5 or >= 157.5 => Cursors.SizeWE,
            < 67.5 => Cursors.SizeNWSE,
            < 112.5 => Cursors.SizeNS,
            _ => Cursors.SizeNESW
        };
    }

    private static void DrawSquare(DrawingContext context, Point center, Brush fill) => context.DrawRectangle(
        fill, AccentPen, new Rect(center.X - HandleSize / 2, center.Y - HandleSize / 2, HandleSize, HandleSize));

    private static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}
