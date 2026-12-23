using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Edycja punktów własnego kształtu.</summary>
/// <param name="changed">Wywoływane po każdej zmianie ścieżki.</param>
/// <param name="expand">
/// Powiększa widget tak, żeby objął podany prostokąt we współrzędnych sprzed zmiany, bez skalowania zawartości.
/// </param>
public sealed partial class PathEditorViewModel(
    WidgetDefinition draft, WidgetViewModel preview, SvgShapeService shapes, Action changed, Action<Rect> expand) : NodeEditorViewModel
{
    /// <summary>Tylu punktów nie da się wygodnie ustawiać ręcznie, a rysowanie uchwytów zaczyna być wolne.</summary>
    private const int MaxNodeCount = 400;

    /// <summary>Tyle krzywa może wystawać poza widget bez powiększania go; to granica błędu zaokrągleń.</summary>
    private const double OverflowTolerance = 0.5;

    private string? _loadedKey;

    public string RestoreText => $"Przywróć kształt początkowy: {GetOriginName(draft.Shape.PathOrigin)}";

    private Size Canvas => new(draft.WidthDip, draft.HeightDip);

    /// <summary>Wczytuje punkty, jeśli ścieżka zmieniła się poza tym edytorem (np. została wpisana ręcznie).</summary>
    public void Sync()
    {
        var key = CreateKey();
        if (key == _loadedKey)
            return;

        // Ścieżkę bez płótna dopasowuje do widgeta jej rozmiar, a ten jest znany dopiero po wczytaniu kształtu.
        var isValid = draft.Shape is { Kind: ShapeKind.CustomPath, PathData: { } data } && SvgPathValidator.FindError(data.Trim()) is null;
        if (isValid && preview.Shape is null)
            return;

        _loadedKey = key;
        SelectedNode = null;
        Path = isValid ? Parse(draft.Shape.PathData!, SvgShapeService.GetCanvas(draft.Shape) ?? preview.Shape!.Geometry.Bounds) : null;
        RestoreShapeCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(RestoreText));
        Redraw();
    }

    /// <summary>Zamienia bieżący kształt widgeta na punkty.</summary>
    /// <returns>False, gdy kształt jest niegotowy albo zbyt złożony.</returns>
    public bool TryConvertCurrentShape()
    {
        if (preview.Shape is null
            || EditablePath.FromGeometry(preview.Shape.CreateClip(Canvas), Matrix.Identity) is not { } path
            || path.Nodes.Count() > MaxNodeCount)
            return false;
        Path = path;
        SelectedNode = null;
        Store();
        if (draft.Shape.Kind != ShapeKind.CustomPath)
        {
            draft.Shape.PathOrigin = draft.Shape.Kind;
            draft.Shape.OriginPathData = draft.Shape.Kind == ShapeKind.UploadedSvg ? draft.Shape.PathData : null;
        }

        OnPropertyChanged(nameof(RestoreText));
        return true;
    }

    /// <summary>Dopasowuje ścieżkę do nowego rozmiaru widgeta.</summary>
    public void Resize(Size previous)
    {
        if (draft.Shape is not { Kind: ShapeKind.CustomPath, PathWidth: not null } || Path is not { } path || previous == Canvas)
            return;
        path.Transform(new Matrix(Canvas.Width / previous.Width, 0, 0, Canvas.Height / previous.Height, 0, 0));
        Store();
    }

    /// <summary>
    /// Kończy zmianę: jeśli kontur wyszedł poza widget, powiększa widget, zamiast obcinać kształt.
    /// W trakcie przeciągania tego nie robimy, bo podgląd zmieniałby skalę pod kursorem.
    /// </summary>
    public override void Settle()
    {
        if (Path is not { } path || draft.Shape.Kind != ShapeKind.CustomPath || SvgShapeService.GetCanvas(draft.Shape) is null)
            return;

        var bounds = Geometry.Parse(path.ToPathData()).Bounds;
        var (left, top) = (GetOverflow(-bounds.Left), GetOverflow(-bounds.Top));
        var (right, bottom) = (GetOverflow(bounds.Right - Canvas.Width), GetOverflow(bounds.Bottom - Canvas.Height));
        if (left + top + right + bottom == 0)
            return;

        var area = new Rect(-left, -top, Canvas.Width + left + right, Canvas.Height + top + bottom);
        path.Transform(new Matrix(1, 0, 0, 1, left, top));
        expand(area);
        Commit();
    }

    // Pełne jednostki, żeby rozmiar widgeta pozostał okrągły.
    private static double GetOverflow(double distance) => distance <= OverflowTolerance ? 0 : Math.Ceiling(distance);

    /// <summary>Nie pozwala rozciągnąć kształtu ponad największy rozmiar widgeta.</summary>
    protected override Point Limit(Point position)
    {
        // Krzywa zawsze leży wewnątrz wielokąta swoich punktów i uchwytów.
        var points = Path!.Nodes.SelectMany(node => new[] { node.Position, node.In ?? node.Position, node.Out ?? node.Position });
        var bounds = points.Aggregate(new Rect(Canvas), Rect.Union);
        const double max = WidgetEditorViewModel.MaxSizeDip;
        return new Point(
            Math.Clamp(position.X, Math.Min(0, bounds.Right - max), Math.Max(Canvas.Width, bounds.Left + max)),
            Math.Clamp(position.Y, Math.Min(0, bounds.Bottom - max), Math.Max(Canvas.Height, bounds.Top + max)));
    }

    /// <summary>Wraca do figury, z której powstała ścieżka, dopasowanej do obecnego rozmiaru widgeta.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreShape))]
    private void RestoreShape()
    {
        if (CreateOriginalPath() is not { } path)
            return;
        Path = path;
        SelectedNode = null;
        Commit();
    }

    private bool CanRestoreShape() => Path is not null;

    private EditablePath? CreateOriginalPath()
    {
        var shape = draft.Shape;
        if (shape.PathOrigin is null or ShapeKind.CustomPath or ShapeKind.UploadedSvg)
        {
            return shape.OriginPathData is { } data && SvgPathValidator.FindError(data.Trim()) is null
                ? Parse(data, canvas: null) : null;
        }

        // Figurę tworzymy od nowa z jej ustawień; przeskalowana miałaby po zmianie rozmiaru nierówne zaokrąglenia.
        var figure = shapes.LoadText(shapes.CreateSvg(new ShapeConfig
        {
            Kind = shape.PathOrigin.Value,
            CornerRadius = shape.CornerRadius,
            PolygonSides = shape.PolygonSides,
            StarPoints = shape.StarPoints,
            StarInnerRadiusRatio = shape.StarInnerRadiusRatio,
            RotationDegrees = shape.RotationDegrees
        }, Canvas));
        return EditablePath.FromGeometry(figure.CreateClip(Canvas), Matrix.Identity);
    }

    private static string GetOriginName(ShapeKind? origin) => origin switch
    {
        ShapeKind.Rectangle => "prostokąt",
        ShapeKind.Ellipse => "koło / elipsa",
        ShapeKind.Polygon => "wielokąt",
        ShapeKind.Star => "gwiazda",
        ShapeKind.UploadedSvg => "plik SVG",
        _ => "wpisana ścieżka"
    };

    /// <param name="canvas">Obszar ścieżki dopasowywany do widgeta; null oznacza prostokąt opisany na konturze.</param>
    private EditablePath? Parse(string pathData, Rect? canvas)
    {
        try
        {
            var outline = Geometry.Parse(pathData.Trim());
            var bounds = canvas ?? outline.Bounds;
            var fitted = ElementLayout.Fit(bounds.Width / bounds.Height, new Rect(Canvas), isCovering: false);
            var matrix = Matrix.Identity;
            matrix.Translate(-bounds.X, -bounds.Y);
            matrix.Scale(fitted.Width / bounds.Width, fitted.Height / bounds.Height);
            matrix.Translate(fitted.X, fitted.Y);
            var path = EditablePath.FromGeometry(outline, matrix);
            return path?.Nodes.Count() <= MaxNodeCount ? path : null;
        }
        catch (FormatException)
        {
            // WPF nie rozumie kilku rzadkich, choć poprawnych zapisów SVG; kształt nadal działa, tylko bez punktów.
            return null;
        }
    }

    protected override void Commit()
    {
        Store();
        changed();
    }

    private void Store()
    {
        draft.Shape.PathData = Path!.ToPathData();
        (draft.Shape.PathWidth, draft.Shape.PathHeight) = (Canvas.Width, Canvas.Height);
        _loadedKey = CreateKey();
        RestoreShapeCommand.NotifyCanExecuteChanged();
        Redraw();
    }

    private string CreateKey() =>
        $"{draft.Shape.Kind}|{draft.Shape.PathWidth}|{draft.Shape.PathHeight}|{Canvas}|{draft.Shape.PathData}";
}
