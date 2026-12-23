using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>
/// Edycja punktów na podglądzie, wspólna dla konturu widgeta i ścieżki ruchu.
/// Współrzędne są w DIP, liczone od lewego górnego rogu widgeta.
/// </summary>
public abstract partial class NodeEditorViewModel : ObservableObject
{
    /// <summary>Punkty zmieniły się i trzeba je odrysować.</summary>
    public event EventHandler? Redrawn;

    /// <summary>Null, gdy nie ma czego edytować.</summary>
    public EditablePath? Path { get; protected set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmoothButtonText))]
    [NotifyCanExecuteChangedFor(nameof(AddNodeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveNodeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleSmoothCommand))]
    public partial PathNode? SelectedNode { get; set; }

    public string SmoothButtonText => SelectedNode?.IsSmooth == true ? "Zrób narożnik" : "Zaokrąglij punkt";

    /// <summary>Punkt, którego nie można przesunąć ani usunąć.</summary>
    public virtual bool IsFixed(PathNode node) => false;

    /// <summary>Przesuwa punkt; po zakończeniu ruchu trzeba wywołać <see cref="Settle"/>.</summary>
    public void MoveNode(PathNode node, Point position)
    {
        if (IsFixed(node))
            return;
        EditablePath.MoveNode(node, Limit(position));
        Commit();
    }

    /// <inheritdoc cref="MoveNode"/>
    public void MoveHandle(PathNode node, bool isOut, Point position)
    {
        EditablePath.MoveHandle(node, isOut, Limit(position));
        Commit();
    }

    public void MoveSelectedBy(double deltaX, double deltaY)
    {
        if (SelectedNode is not { } node)
            return;
        MoveNode(node, node.Position + new Vector(deltaX, deltaY));
        Settle();
    }

    public void InsertNode(PathHit hit)
    {
        SelectedNode = EditablePath.InsertNode(hit.Figure, hit.Index, hit.Position);
        Commit();
    }

    /// <summary>Kończy zmianę, której skutków nie można pokazywać w trakcie przeciągania.</summary>
    public virtual void Settle()
    {
    }

    /// <summary>Dodaje punkt za zaznaczonym.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void AddNode()
    {
        if (SelectedNode is not { } node || Path is not { } path)
            return;
        SelectedNode = path.AddNodeAfter(node);
        Commit();
        Settle();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveNode))]
    private void RemoveNode()
    {
        if (SelectedNode is not { } node || Path?.RemoveNode(node) != true)
            return;
        SelectedNode = null;
        Commit();
        Settle();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ToggleSmooth()
    {
        if (SelectedNode is not { } node)
            return;
        Path?.ToggleSmooth(node);
        OnPropertyChanged(nameof(SmoothButtonText));
        Commit();
        Settle();
    }

    protected abstract Point Limit(Point position);

    /// <summary>Zapisuje zmienione punkty i zgłasza zmianę.</summary>
    protected abstract void Commit();

    protected void Redraw() => Redrawn?.Invoke(this, EventArgs.Empty);

    private bool HasSelection() => SelectedNode is not null;

    private bool CanRemoveNode() => SelectedNode is { } node && !IsFixed(node);
}
