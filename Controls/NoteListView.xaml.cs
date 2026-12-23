using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Giorgio.Interop;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Lista, którą odhacza się i uzupełnia wprost na widgecie.</summary>
public partial class NoteListView : UserControl
{
    internal static readonly TimeSpan StrikeDuration = TimeSpan.FromMilliseconds(350);

    /// <summary>Kolejność w tym widoku. Zależy od jego rozmiaru, więc nie należy do listy wspólnej z miniaturą na mapie.</summary>
    private readonly ObservableCollection<NoteItemViewModel> _shown = [];

    /// <summary>Pozycje, które mają już miejsce na końcu; świeżo odhaczone dołączają do nich z opóźnieniem.</summary>
    private readonly HashSet<NoteItemViewModel> _sunk = [];

    /// <summary>Liczy od ostatniego odhaczenia, żeby lista nie przesuwała się w trakcie klikania kolejnych pozycji.</summary>
    private readonly DispatcherTimer _sinkTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>Cofnięta pozycja wraca na swoje miejsce, gdy kreska zdąży zniknąć.</summary>
    private readonly DispatcherTimer _returnTimer = new() { Interval = StrikeDuration + TimeSpan.FromMilliseconds(150) };

    private readonly SmoothScroller _scroller;
    private NoteListContentViewModel? _viewModel;
    private TextBox? _editor;
    private KeyboardAccess? _keyboard;
    private bool _isOverflowing;

    public NoteListView()
    {
        InitializeComponent();
        List.ItemsSource = _shown;
        _sinkTimer.Tick += (_, _) => SinkDone();
        _returnTimer.Tick += (_, _) => UpdateOrder();
        _scroller = new SmoothScroller(Scroller);
        DataContextChanged += OnDataContextChanged;
        Unloaded += (_, _) =>
        {
            _sinkTimer.Stop();
            _returnTimer.Stop();
            EndEdit(isAccepted: true, returnFocus: false);
        };
        foreach (var box in new[] { TitleBox, AddBox })
        {
            box.PreviewKeyDown += OnEditorKeyDown;
            box.LostKeyboardFocus += (_, _) => EndEdit(isAccepted: true, returnFocus: false);
        }
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        // Przyciski nie zabierają fokusu, więc same nie zakończyłyby pisania. Zmiana aktywnego okna
        // w trakcie kliknięcia przerwałaby je, dlatego klawiatura wraca dopiero po przejściu gdzie indziej.
        if (_editor is { IsMouseOver: false })
            EndEdit(isAccepted: true, returnFocus: false);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Tekst wpisany w starą listę trafia jeszcze do niej.
        EndEdit(isAccepted: true, returnFocus: true);
        // Słabe powiązanie: miniatury na mapie znikają bez jawnego odpinania, a widget żyje dłużej od nich.
        if (_viewModel is not null)
            WeakEventManager<NoteListContentViewModel, EventArgs>.RemoveHandler(_viewModel, nameof(NoteListContentViewModel.Edited), OnEdited);
        _viewModel = e.NewValue as NoteListContentViewModel;
        if (_viewModel is not null)
            WeakEventManager<NoteListContentViewModel, EventArgs>.AddHandler(_viewModel, nameof(NoteListContentViewModel.Edited), OnEdited);
        SinkDone();
    }

    private void OnEdited(object? sender, EventArgs e)
    {
        if (_viewModel is null)
            return;
        var hasReturned = _sunk.RemoveWhere(item => !item.IsDone) > 0;
        _sinkTimer.Stop();
        if (_viewModel.Items.Any(item => item.IsDone && !_sunk.Contains(item)))
            _sinkTimer.Start();
        if (_viewModel.Items.Count != _shown.Count)
            UpdateOrder();
        else if (hasReturned)
            _returnTimer.Start();
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Zdarzenia pól tekstowych też tu docierają. Kolejność nie wpływa na łączną wysokość, więc wynik się nie zapętli.
        var isOverflowing = Scroller.ScrollableHeight > 0.5;
        if (e.OriginalSource != Scroller || isOverflowing == _isOverflowing)
            return;
        _isOverflowing = isOverflowing;
        Dispatcher.BeginInvoke(UpdateOrder, DispatcherPriority.Loaded);
    }

    private void SinkDone()
    {
        _sinkTimer.Stop();
        _sunk.Clear();
        _sunk.UnionWith((_viewModel?.Items ?? []).Where(item => item.IsDone));
        UpdateOrder();
    }

    /// <summary>Gdy lista się nie mieści, odhaczone pozycje schodzą na koniec; w przeciwnym razie zostają na swoich miejscach.</summary>
    private void UpdateOrder()
    {
        _returnTimer.Stop();
        IReadOnlyList<NoteItemViewModel> items = _viewModel?.Items ?? [];
        List<NoteItemViewModel> target = _isOverflowing ? [.. items.OrderBy(_sunk.Contains)] : [.. items];

        // Zmiany po jednej, żeby nietknięte wiersze nie tworzyły się od nowa i nie gubiły animacji.
        for (var i = _shown.Count - 1; i >= 0; i--)
        {
            if (!target.Contains(_shown[i]))
                _shown.RemoveAt(i);
        }

        for (var i = 0; i < target.Count; i++)
        {
            var current = _shown.IndexOf(target[i]);
            if (current < 0)
                _shown.Insert(i, target[i]);
            else if (current != i)
                _shown.Move(current, i);
        }
    }

    // --- Przewijanie ---

    private void Reveal(NoteItemViewModel item)
    {
        if (List.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement row)
            return;
        var top = row.TranslatePoint(default, List).Y;
        if (top < Scroller.VerticalOffset)
            _scroller.ScrollTo(top);
        else if (top + row.ActualHeight > Scroller.VerticalOffset + Scroller.ViewportHeight)
            _scroller.ScrollTo(top + row.ActualHeight - Scroller.ViewportHeight);
    }

    // --- Pisanie ---

    private void OnTitleClick(object sender, RoutedEventArgs e) => BeginEdit(TitleBox, TitleButton, _viewModel?.Title ?? "");

    private void OnAddClick(object sender, RoutedEventArgs e) => BeginEdit(AddBox, AddButton, "");

    private void BeginEdit(TextBox box, Button button, string text)
    {
        EndEdit(isAccepted: true, returnFocus: false);
        if (_viewModel is null || PresentationSource.FromVisual(this) is not HwndSource source)
            return;

        box.Text = text;
        box.Visibility = Visibility.Visible;
        button.Visibility = Visibility.Hidden;
        _keyboard = new KeyboardAccess(source.Handle);
        _keyboard.Begin();
        // Ukryte dotąd pole przyjmie fokus dopiero po ułożeniu.
        UpdateLayout();
        _editor = box;
        box.Focus();
        box.SelectAll();
    }

    private void EndEdit(bool isAccepted, bool returnFocus)
    {
        if (_editor is not { } box)
            return;
        // Najpierw, bo ukrycie pola odbiera mu fokus i wywołuje tę metodę ponownie.
        _editor = null;
        if (isAccepted)
            Accept(box);
        box.Visibility = Visibility.Collapsed;
        (box == TitleBox ? TitleButton : AddButton).Visibility = Visibility.Visible;
        _keyboard?.End(returnFocus);
        _keyboard = null;
    }

    private void Accept(TextBox box)
    {
        if (box == TitleBox)
        {
            _viewModel?.Rename(box.Text);
        }
        else if (_viewModel?.Add(box.Text) is { } added)
        {
            Dispatcher.BeginInvoke(() => Reveal(added), DispatcherPriority.Background);
        }
    }

    private void OnEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            EndEdit(isAccepted: false, returnFocus: true);
        }
        else if (e.Key == Key.Enter && sender == AddBox && !string.IsNullOrWhiteSpace(AddBox.Text))
        {
            // Pole zostaje otwarte, żeby od razu wpisać następną pozycję.
            Accept(AddBox);
            AddBox.Clear();
        }
        else if (e.Key == Key.Enter)
        {
            EndEdit(isAccepted: true, returnFocus: true);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }
}
