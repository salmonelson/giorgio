using System.Windows;
using System.Windows.Media;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Edycja ścieżki, po której porusza się element. Zaczyna się ona zawsze w środku elementu.</summary>
/// <param name="changed">Wywoływane po każdej zmianie ścieżki.</param>
public sealed class MotionEditorViewModel(WidgetDefinition draft, WidgetViewModel preview, Action changed) : NodeEditorViewModel
{
    private AnimationConfig? _animation;
    private string? _loadedKey;

    /// <summary>Poruszający się element; null, gdy ścieżki nie ma na podglądzie.</summary>
    public WidgetElement? Element { get; private set; }

    private Size Canvas => new(draft.WidthDip, draft.HeightDip);

    /// <param name="animation">Null, gdy wybrana animacja nie jest ruchem.</param>
    public void Show(AnimationConfig? animation)
    {
        _animation = animation;
        Sync();
    }

    /// <summary>Uwzględnia zmianę ścieżki, elementu, jego położenia lub rozmiaru widgeta.</summary>
    public void Sync()
    {
        Element = _animation is null ? null : draft.Elements.Find(element => element.Id == _animation.ElementId);
        var key = CreateKey();
        if (key == _loadedKey)
            return;

        _loadedKey = key;
        SelectedNode = null;
        Path = _animation is null || Element is null ? null
            : Load(_animation.PathData) ?? Load(AnimationConfig.DefaultPathData);
        Redraw();
    }

    /// <summary>Zastępuje ścieżkę prostą linią.</summary>
    public void ResetPath()
    {
        if (_animation is null)
            return;
        _animation.PathData = AnimationConfig.DefaultPathData;
        Sync();
        changed();
    }

    /// <summary>Początek ścieżki to miejsce elementu na co dzień; przesuwa się go razem z elementem.</summary>
    public override bool IsFixed(PathNode node) => Path?.Figures[0][0] == node;

    /// <summary>Zostawia elementowi miejsce na całkowity wyjazd poza widget.</summary>
    protected override Point Limit(Point position) => new(
        Math.Clamp(position.X, -Canvas.Width, 2 * Canvas.Width), Math.Clamp(position.Y, -Canvas.Height, 2 * Canvas.Height));

    protected override void Commit()
    {
        if (_animation is null || Path is not { } path)
            return;
        var toStored = GetMatrix();
        toStored.Invert();
        path.Transform(toStored);
        _animation.PathData = path.ToPathData();
        path.Transform(GetMatrix());
        _loadedKey = CreateKey();
        Redraw();
        changed();
    }

    private EditablePath? Load(string pathData)
    {
        if (MotionPath.Parse(pathData) is not { } outline
            || EditablePath.FromGeometry(outline, Matrix.Identity, isClosed: false) is not { } path)
            return null;
        // Element porusza się tylko po pierwszej linii i względem jej początku.
        path.Figures.RemoveRange(1, path.Figures.Count - 1);
        var start = path.Figures[0][0].Position;
        path.Transform(new Matrix(1, 0, 0, 1, -start.X, -start.Y));
        path.Transform(GetMatrix());
        return path;
    }

    /// <returns>Przekształcenie zapisanych współrzędnych na współrzędne widgeta.</returns>
    private Matrix GetMatrix()
    {
        var center = GetCenter();
        return new Matrix(
            Canvas.Width / MotionPath.UnitsPerWidget, 0, 0, Canvas.Height / MotionPath.UnitsPerWidget, center.X, center.Y);
    }

    private Point GetCenter()
    {
        if (Element is null)
            return default;
        var rect = ElementLayout.ToRect(preview.GetFrame(Element), Canvas);
        return new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
    }

    private string CreateKey() => $"{_animation?.Id}|{_animation?.PathData}|{Element?.Id}|{Canvas}|{GetCenter()}";
}
