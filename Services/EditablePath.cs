using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Giorgio.Services;

/// <summary>Punkt konturu z uchwytami krzywych po obu stronach; brak uchwytu oznacza prostą linię.</summary>
public sealed class PathNode(Point position)
{
    public Point Position { get; set; } = position;

    /// <summary>Uchwyt krzywej dochodzącej do punktu.</summary>
    public Point? In { get; set; }

    /// <summary>Uchwyt krzywej wychodzącej z punktu.</summary>
    public Point? Out { get; set; }

    /// <summary>Uchwyty leżą na jednej prostej, więc kontur nie ma w tym miejscu załamania.</summary>
    public bool IsSmooth { get; set; }
}

/// <param name="Distance">Odległość od podanego punktu.</param>
/// <param name="Index">Numer punktu, od którego zaczyna się odcinek.</param>
/// <param name="Position">Miejsce na odcinku, 0..1.</param>
public sealed record PathHit(double Distance, List<PathNode> Figure, int Index, double Position);

/// <summary>Kontur albo otwarta linia rozłożona na punkty, które można przesuwać.</summary>
public sealed class EditablePath
{
    private const int MinClosedNodeCount = 3;
    private const int MinOpenNodeCount = 2;
    private const int SamplesPerSegment = 24;

    private EditablePath(List<List<PathNode>> figures, bool isClosed)
    {
        Figures = figures;
        IsClosed = isClosed;
    }

    /// <summary>Ostatni punkt każdej figury łączy się z pierwszym.</summary>
    public bool IsClosed { get; }

    public List<List<PathNode>> Figures { get; }

    public IEnumerable<PathNode> Nodes => Figures.SelectMany(figure => figure);

    /// <param name="transform">Przekształcenie nakładane na punkty.</param>
    /// <param name="isClosed">Czy traktować figury jako zamknięte, niezależnie od ich zapisu.</param>
    /// <returns>Null, gdy kontur nie zawiera żadnej figury.</returns>
    public static EditablePath? FromGeometry(Geometry geometry, Matrix transform, bool isClosed = true)
    {
        // Przekształcenie nakładamy sami, bo łuki po rozciągnięciu przestają być łukami; krzywym to nie szkodzi.
        var matrix = SvgShape.GetMatrix(geometry) * transform;
        var plain = geometry.Clone();
        plain.Transform = null;

        var figures = new List<List<PathNode>>();
        foreach (var source in PathGeometry.CreateFromGeometry(plain).Figures)
        {
            var figure = ReadFigure(source, isClosed);
            if (figure.Count < 2)
                continue;
            foreach (var node in figure)
            {
                node.Position = matrix.Transform(node.Position);
                node.In = node.In is { } before ? matrix.Transform(before) : null;
                node.Out = node.Out is { } after ? matrix.Transform(after) : null;
                node.IsSmooth = HasAlignedHandles(node);
            }

            figures.Add(figure);
        }

        return figures.Count == 0 ? null : new EditablePath(figures, isClosed);
    }

    /// <returns>Zawartość atrybutu „d”.</returns>
    public string ToPathData()
    {
        var text = new StringBuilder();
        void Append(char command, params Point[] points)
        {
            if (text.Length > 0)
                text.Append(' ');
            text.Append(command).AppendJoin(' ', points.Select(point =>
                string.Create(CultureInfo.InvariantCulture, $"{point.X:0.###} {point.Y:0.###}")));
        }

        foreach (var figure in Figures)
        {
            Append('M', figure[0].Position);
            for (var i = 0; i < GetSegmentCount(figure); i++)
            {
                var (start, end) = GetSegment(figure, i);
                if (start.Out is null && end.In is null)
                {
                    // Prostą zamykającą figurę dorysowuje samo Z.
                    if (!IsClosed || i < figure.Count - 1)
                        Append('L', end.Position);
                }
                else
                {
                    Append('C', start.Out ?? start.Position, end.In ?? end.Position, end.Position);
                }
            }

            if (IsClosed)
                text.Append(" Z");
        }

        return text.ToString();
    }

    public void Transform(Matrix matrix)
    {
        foreach (var node in Nodes)
        {
            node.Position = matrix.Transform(node.Position);
            node.In = node.In is { } before ? matrix.Transform(before) : null;
            node.Out = node.Out is { } after ? matrix.Transform(after) : null;
        }
    }

    /// <summary>Przesuwa punkt razem z jego uchwytami.</summary>
    public static void MoveNode(PathNode node, Point position)
    {
        var offset = position - node.Position;
        node.Position = position;
        node.In += offset;
        node.Out += offset;
    }

    /// <summary>Przesuwa uchwyt; w gładkim punkcie przeciwny uchwyt obraca się razem z nim.</summary>
    public static void MoveHandle(PathNode node, bool isOut, Point position)
    {
        if (isOut)
            node.Out = position;
        else
            node.In = position;

        var direction = node.Position - position;
        if (!node.IsSmooth || direction.Length < 1e-6 || (isOut ? node.In : node.Out) is not { } opposite)
            return;
        direction.Normalize();
        var moved = node.Position + direction * (opposite - node.Position).Length;
        if (isOut)
            node.In = moved;
        else
            node.Out = moved;
    }

    /// <summary>Zamienia narożnik w łagodny łuk i odwrotnie.</summary>
    public void ToggleSmooth(PathNode node)
    {
        if (node.IsSmooth)
        {
            node.In = node.Out = null;
            node.IsSmooth = false;
            return;
        }

        var figure = FindFigure(node);
        var index = figure.IndexOf(node);
        var isStart = !IsClosed && index == 0;
        var isEnd = !IsClosed && index == figure.Count - 1;
        var previous = isStart ? node.Position : figure[(index + figure.Count - 1) % figure.Count].Position;
        var next = isEnd ? node.Position : figure[(index + 1) % figure.Count].Position;
        var direction = next - previous;
        if (direction.Length < 1e-6)
            return;
        direction.Normalize();
        // Końce linii mają uchwyt tylko od strony sąsiada.
        node.In = isStart ? null : node.Position - direction * (node.Position - previous).Length / 3;
        node.Out = isEnd ? null : node.Position + direction * (next - node.Position).Length / 3;
        node.IsSmooth = true;
    }

    public PathHit? FindNearestSegment(Point point)
    {
        PathHit? best = null;
        foreach (var figure in Figures)
        {
            for (var i = 0; i < GetSegmentCount(figure); i++)
            {
                for (var step = 0; step <= SamplesPerSegment; step++)
                {
                    var position = step / (double)SamplesPerSegment;
                    var distance = (GetPoint(figure, i, position) - point).Length;
                    if (best is null || distance < best.Distance)
                        best = new PathHit(distance, figure, i, position);
                }
            }
        }

        return best;
    }

    /// <summary>Dodaje punkt na odcinku bez zmiany konturu.</summary>
    public static PathNode InsertNode(List<PathNode> figure, int index, double position)
    {
        var (start, end) = GetSegment(figure, index);
        var node = new PathNode(GetPoint(figure, index, position));
        if (start.Out is not null || end.In is not null)
        {
            // Podział krzywej algorytmem de Casteljau.
            var (a, b, c, d) = (start.Position, start.Out ?? start.Position, end.In ?? end.Position, end.Position);
            var (ab, bc, cd) = (Mix(a, b, position), Mix(b, c, position), Mix(c, d, position));
            start.Out = ab;
            end.In = cd;
            node.In = Mix(ab, bc, position);
            node.Out = Mix(bc, cd, position);
            node.IsSmooth = true;
        }

        figure.Insert(index + 1, node);
        return node;
    }

    /// <summary>Dodaje punkt w połowie odcinka za podanym, a za ostatnim punktem linii przedłuża ją.</summary>
    public PathNode AddNodeAfter(PathNode node)
    {
        var figure = FindFigure(node);
        var index = figure.IndexOf(node);
        if (IsClosed || index < figure.Count - 1)
            return InsertNode(figure, index, 0.5);
        var added = new PathNode(node.Position + (node.Position - figure[index - 1].Position) / 2);
        figure.Add(added);
        return added;
    }

    /// <returns>False, gdy usunięcie punktu zlikwidowałoby ostatnią figurę.</returns>
    public bool RemoveNode(PathNode node)
    {
        var figure = FindFigure(node);
        if (figure.Count > (IsClosed ? MinClosedNodeCount : MinOpenNodeCount))
        {
            figure.Remove(node);
            if (!IsClosed)
                figure[0].In = figure[^1].Out = null;
            return true;
        }

        return Figures.Count > 1 && Figures.Remove(figure);
    }

    public List<PathNode> FindFigure(PathNode node) => Figures.First(figure => figure.Contains(node));

    private static Point GetPoint(List<PathNode> figure, int index, double position)
    {
        var (start, end) = GetSegment(figure, index);
        if (start.Out is null && end.In is null)
            return Mix(start.Position, end.Position, position);
        var (a, b, c, d) = (start.Position, start.Out ?? start.Position, end.In ?? end.Position, end.Position);
        var (ab, bc, cd) = (Mix(a, b, position), Mix(b, c, position), Mix(c, d, position));
        return Mix(Mix(ab, bc, position), Mix(bc, cd, position), position);
    }

    private int GetSegmentCount(List<PathNode> figure) => IsClosed ? figure.Count : figure.Count - 1;

    private static (PathNode Start, PathNode End) GetSegment(List<PathNode> figure, int index) =>
        (figure[index], figure[(index + 1) % figure.Count]);

    private static Point Mix(Point from, Point to, double position) => from + (to - from) * position;

    private static bool IsSamePlace(Point first, Point second) => (first - second).Length < 1e-3;

    private static bool HasAlignedHandles(PathNode node)
    {
        if (node.In is not { } before || node.Out is not { } after)
            return false;
        var (left, right) = (node.Position - before, after - node.Position);
        return left.Length > 1e-6 && right.Length > 1e-6 && Math.Abs(Vector.AngleBetween(left, right)) < 1;
    }

    private static List<PathNode> ReadFigure(PathFigure source, bool isClosed)
    {
        var figure = new List<PathNode> { new(source.StartPoint) };
        void AddCurve(Point first, Point second, Point end)
        {
            figure[^1].Out = first;
            figure.Add(new PathNode(end) { In = second });
        }

        void AddQuadratic(Point control, Point end)
        {
            var start = figure[^1].Position;
            AddCurve(Mix(start, control, 2.0 / 3), Mix(end, control, 2.0 / 3), end);
        }

        foreach (var segment in source.Segments)
        {
            switch (segment)
            {
                case LineSegment line:
                    figure.Add(new PathNode(line.Point));
                    break;
                case PolyLineSegment lines:
                    figure.AddRange(lines.Points.Select(point => new PathNode(point)));
                    break;
                case BezierSegment curve:
                    AddCurve(curve.Point1, curve.Point2, curve.Point3);
                    break;
                case PolyBezierSegment curves:
                    for (var i = 0; i + 2 < curves.Points.Count; i += 3)
                        AddCurve(curves.Points[i], curves.Points[i + 1], curves.Points[i + 2]);
                    break;
                case QuadraticBezierSegment curve:
                    AddQuadratic(curve.Point1, curve.Point2);
                    break;
                case PolyQuadraticBezierSegment curves:
                    for (var i = 0; i + 1 < curves.Points.Count; i += 2)
                        AddQuadratic(curves.Points[i], curves.Points[i + 1]);
                    break;
                case ArcSegment arc:
                    foreach (var (first, second, end) in ConvertArc(figure[^1].Position, arc))
                        AddCurve(first, second, end);
                    break;
            }
        }

        // Wczytane figury powtarzają czasem punkt. Po przesunięciu jednego drugi zostawałby na starym miejscu.
        for (var i = figure.Count - 1; i > 0; i--)
        {
            var (previous, node) = (figure[i - 1], figure[i]);
            var isLoop = !IsSamePlace(previous.Out ?? previous.Position, node.In ?? node.Position)
                || !IsSamePlace(previous.Out ?? previous.Position, previous.Position);
            if (!IsSamePlace(previous.Position, node.Position) || isLoop)
                continue;
            previous.Out = node.Out;
            figure.RemoveAt(i);
        }

        // Ostatni punkt często powtarza pierwszy; w zamkniętej figurze to jeden punkt.
        if (isClosed && figure.Count > 1 && IsSamePlace(figure[^1].Position, figure[0].Position))
        {
            figure[0].In = figure[^1].In;
            figure.RemoveAt(figure.Count - 1);
        }

        return figure;
    }

    /// <summary>Zamienia łuk elipsy na krzywe Béziera, każda najwyżej na ćwierć obrotu.</summary>
    private static IEnumerable<(Point First, Point Second, Point End)> ConvertArc(Point start, ArcSegment arc)
    {
        var end = arc.Point;
        double radiusX = Math.Abs(arc.Size.Width), radiusY = Math.Abs(arc.Size.Height);
        if (radiusX < 1e-9 || radiusY < 1e-9 || start == end)
        {
            yield return (start, end, end);
            yield break;
        }

        // Wyznaczenie środka według specyfikacji SVG, dodatek B.2.4.
        var tilt = arc.RotationAngle * Math.PI / 180;
        var (sin, cos) = Math.SinCos(tilt);
        double halfX = (start.X - end.X) / 2, halfY = (start.Y - end.Y) / 2;
        double x = cos * halfX + sin * halfY, y = -sin * halfX + cos * halfY;
        var size = x * x / (radiusX * radiusX) + y * y / (radiusY * radiusY);
        if (size > 1)
        {
            radiusX *= Math.Sqrt(size);
            radiusY *= Math.Sqrt(size);
        }

        double squareX = radiusX * radiusX, squareY = radiusY * radiusY;
        var divisor = squareX * y * y + squareY * x * x;
        var factor = Math.Sqrt(Math.Max(0, squareX * squareY / divisor - 1));
        var isClockwise = arc.SweepDirection == SweepDirection.Clockwise;
        if (arc.IsLargeArc == isClockwise)
            factor = -factor;
        double centerX = factor * radiusX * y / radiusY, centerY = -factor * radiusY * x / radiusX;

        var angle = Math.Atan2((y - centerY) / radiusY, (x - centerX) / radiusX);
        var sweep = Math.Atan2((-y - centerY) / radiusY, (-x - centerX) / radiusX) - angle;
        if (isClockwise && sweep < 0)
            sweep += 2 * Math.PI;
        else if (!isClockwise && sweep > 0)
            sweep -= 2 * Math.PI;

        Point Map(double u, double v) => new(
            cos * (radiusX * u + centerX) - sin * (radiusY * v + centerY) + (start.X + end.X) / 2,
            sin * (radiusX * u + centerX) + cos * (radiusY * v + centerY) + (start.Y + end.Y) / 2);

        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) - 1e-6));
        var step = sweep / count;
        var reach = 4.0 / 3 * Math.Tan(step / 4);
        for (var i = 0; i < count; i++)
        {
            var (sin1, cos1) = Math.SinCos(angle + i * step);
            var (sin2, cos2) = Math.SinCos(angle + (i + 1) * step);
            yield return (
                Map(cos1 - reach * sin1, sin1 + reach * cos1), Map(cos2 + reach * sin2, sin2 - reach * cos2),
                i == count - 1 ? end : Map(cos2, sin2));
        }
    }
}
