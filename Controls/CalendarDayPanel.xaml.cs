using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Giorgio.Interop;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Zawartość panelu dnia. O jego miejscu i animacji decyduje <see cref="CalendarView"/>.</summary>
public partial class CalendarDayPanel : UserControl
{
    private CalendarDayViewModel? _day;
    private KeyboardAccess? _keyboard;

    public CalendarDayPanel()
    {
        InitializeComponent();
        _ = new SmoothScroller(ListScroller);
        _ = new SmoothScroller(FormScroller);
        DataContextChanged += (_, e) =>
        {
            if (_day is not null)
                _day.PropertyChanged -= OnDayPropertyChanged;
            _day = e.NewValue as CalendarDayViewModel;
            if (_day is not null)
                _day.PropertyChanged += OnDayPropertyChanged;
        };
        IsKeyboardFocusWithinChanged += OnKeyboardFocusChanged;
    }

    /// <summary>Użytkownik przeszedł do innego okna, nie wpisawszy niczego do formularza.</summary>
    public event EventHandler? Abandoned;

    /// <param name="scale">Wielkość pisma względem zaprojektowanej, zgodna z powiększeniem kalendarza.</param>
    public void Show(CalendarDayViewModel day, double scale)
    {
        Body.LayoutTransform = new ScaleTransform(scale, scale);
        IsHitTestVisible = true;
        DataContext = day;
        FormScroller.ScrollToTop();
        ListScroller.ScrollToTop();
        // Treść pojawia się, gdy panel zdąży się trochę rozwinąć.
        Body.BeginAnimation(OpacityProperty, null);
        Body.Opacity = 0;
        Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(80) });
    }

    /// <summary>Stawia kursor w nazwie, jeśli otwarty jest formularz.</summary>
    public void FocusForm()
    {
        if (_day is not { IsForm: true } || TitleBox.IsKeyboardFocused)
            return;
        BeginKeyboard();
        // Ukryte dotąd pole przyjmie fokus dopiero po ułożeniu.
        UpdateLayout();
        TitleBox.Focus();
        TitleBox.CaretIndex = TitleBox.Text.Length;
    }

    /// <param name="returnFocus">Oddaje klawiaturę oknu, które było aktywne przed pisaniem.</param>
    public void ReleaseKeyboard(bool returnFocus)
    {
        // Najpierw, bo oddanie klawiatury odbiera fokus i wywołuje tę metodę ponownie.
        var keyboard = _keyboard;
        _keyboard = null;
        keyboard?.End(returnFocus);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        // Powrót do niedokończonego formularza po pracy w innym oknie.
        if (_day is { IsForm: true })
            BeginKeyboard();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_day is not { IsForm: true } day)
            return;
        if (e.Key == Key.Escape)
        {
            day.CancelCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (!DescriptionBox.IsKeyboardFocused || Keyboard.Modifiers == ModifierKeys.Control))
        {
            if (day.SaveCommand.CanExecute(null))
                day.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnDayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CalendarDayViewModel.IsForm) || _day is null)
            return;
        if (_day.IsForm)
            FocusForm();
        else
            ReleaseKeyboard(returnFocus: true);
    }

    private void OnKeyboardFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsKeyboardFocusWithin || _keyboard is null)
            return;
        ReleaseKeyboard(returnFocus: false);
        if (_day is { IsForm: true, HasUnsavedChanges: false })
            Abandoned?.Invoke(this, EventArgs.Empty);
    }

    private void BeginKeyboard()
    {
        if (_keyboard is not null || PresentationSource.FromVisual(this) is not HwndSource source)
            return;
        _keyboard = new KeyboardAccess(source.Handle);
        _keyboard.Begin();
    }
}
