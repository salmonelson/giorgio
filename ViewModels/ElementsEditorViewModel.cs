using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Pozycja listy elementów: element widgeta albo część odtwarzacza.</summary>
/// <param name="part">Null dla zwykłego elementu.</param>
public sealed partial class ElementItem(WidgetElement element, MediaPartKind? part, string name) : ObservableObject
{
    public WidgetElement Element { get; } = element;
    public MediaPartKind? Part { get; } = part;

    [ObservableProperty]
    public partial string Name { get; set; } = name;

    public Thickness Indent => new(Part is null ? 0 : 20, 1, 0, 1);
}

/// <summary>Układanie elementów wewnątrz widgeta. Ramki w interfejsie są w DIP od lewego górnego rogu.</summary>
public sealed partial class ElementsEditorViewModel : ObservableObject
{
    private const double MinSizeDip = 4;
    private const int SecondsPerMinute = 60;
    private const int SecondsPerHour = 60 * 60;

    private readonly WidgetDefinition _draft;
    private readonly WidgetViewModel _preview;
    private readonly Action<bool> _changed;
    private int _slideUnit = 1;

    /// <param name="changed">Wywoływane po zmianie; argument mówi, czy trzeba coś wczytać, czy wystarczy odrysować.</param>
    public ElementsEditorViewModel(WidgetDefinition draft, WidgetViewModel preview, Action<bool> changed)
    {
        _draft = draft;
        _preview = preview;
        _changed = changed;
        Items = CreateItems();
    }

    /// <summary>Zmieniło się zaznaczenie lub położenie elementu.</summary>
    public event EventHandler? Redrawn;

    /// <summary>Od wierzchu do spodu.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ElementItem> Items { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(FillCommand))]
    [NotifyCanExecuteChangedFor(nameof(CenterCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreAspectCommand))]
    [NotifyCanExecuteChangedFor(nameof(ArrangeAutomaticallyCommand))]
    public partial ElementItem? SelectedItem { get; set; }

    public bool HasSelection => SelectedItem is not null;
    public bool IsMedia => _draft.Type == WidgetType.MediaPlayer;
    public bool IsElementSelected => SelectedItem is { Part: null };
    public bool IsPartSelected => SelectedItem is { Part: not null };
    public bool IsSlideshowSelected => IsElementSelected && SelectedItem!.Element.Kind == ElementKind.Slideshow;
    public bool IsPictureSelected => IsElementSelected && SelectedItem!.Element.Kind is ElementKind.Image or ElementKind.Cover;
    public bool IsTextSelected => IsElementSelected && SelectedItem!.Element.Kind == ElementKind.Text;
    public bool IsPlayerSelected => IsElementSelected && IsMedia && SelectedItem!.Element.Kind == ElementKind.Content;
    public bool IsContentSelected => IsElementSelected && SelectedItem!.Element.Kind == ElementKind.Content;

    /// <summary>Podział na tło i resztę ma znaczenie tylko wtedy, gdy efekt dotyczy samego tła.</summary>
    public bool CanChooseBackground => IsElementSelected && !IsContentSelected
        && _draft is { CanShowEffect: true, EffectScope: EffectScope.Background };

    public bool CanColorPart => IsPartSelected && SelectedItem!.Part != MediaPartKind.Cover;
    public bool CanAlignPart => SelectedItem?.Part is MediaPartKind.Title or MediaPartKind.Artist;
    public bool CanRoundPart => SelectedItem?.Part is MediaPartKind.Cover or MediaPartKind.Progress;

    // --- Położenie ---

    public double X
    {
        get => GetSelectedRect().X;
        set => MoveSelected(value, Y);
    }

    public double Y
    {
        get => GetSelectedRect().Y;
        set => MoveSelected(X, value);
    }

    public double Width
    {
        get => GetSelectedRect().Width;
        set => ResizeSelected(value, Height);
    }

    public double Height
    {
        get => GetSelectedRect().Height;
        set => ResizeSelected(Width, value);
    }

    public double Rotation
    {
        get => SelectedItem is { } item ? GetFrame(item).Rotation : 0;
        set
        {
            if (SelectedItem is { } item && value != Rotation)
                SetFrame(item, GetFrame(item) with { Rotation = value });
        }
    }

    public double OpacityPercent
    {
        get => (SelectedItem?.Element.Opacity ?? 1) * 100;
        set => EditElement(OpacityPercent, value, element => element.Opacity = Math.Clamp(value / 100, 0, 1));
    }

    public bool FlipHorizontal
    {
        get => SelectedItem?.Element.FlipHorizontal ?? false;
        set => EditElement(FlipHorizontal, value, element => element.FlipHorizontal = value);
    }

    public bool FlipVertical
    {
        get => SelectedItem?.Element.FlipVertical ?? false;
        set => EditElement(FlipVertical, value, element => element.FlipVertical = value);
    }

    /// <summary>Element należy do tła, więc obejmuje go efekt nałożony na samo tło.</summary>
    public bool IsInBackground
    {
        get => SelectedItem is { } item && _draft.IsInBackground(item.Element);
        set => EditElement(IsInBackground, value, element => element.IsBackground = value);
    }

    // --- Tekst ---

    /// <summary>Któryś napis może wychodzić poza widget, więc podgląd potrzebuje na niego miejsca.</summary>
    public bool HasOverflow => _draft.Elements.Exists(element => element.Text is { CanOverflow: true });

    public string Text
    {
        get => SelectedText.Value;
        set
        {
            EditText(Text, value, text => text.Value = value);
            // Zmiana w miejscu: podmiana listy zabrałaby fokus polu, w którym użytkownik właśnie pisze.
            if (IsTextSelected)
                SelectedItem!.Name = GetName(SelectedItem.Element);
        }
    }

    public string TextFont
    {
        get => SelectedText.FontFamily;
        set
        {
            // Lista odsyła null, gdy zapisanej czcionki nie ma na tym komputerze.
            if (string.IsNullOrEmpty(value))
                return;
            EditText(TextFont, value, text => text.FontFamily = value);
            OnPropertyChanged(nameof(TextWeightOptions));
            OnPropertyChanged(nameof(HasTextWeights));
            OnPropertyChanged(nameof(TextWeight));
        }
    }

    public IReadOnlyList<Option<int>> TextWeightOptions => WidgetEditorViewModel.GetWeightOptions(TextFont);
    public bool HasTextWeights => TextWeightOptions.Count > 1;

    /// <summary>Używana grubość; zapisana może być inna, jeśli czcionka jej nie ma.</summary>
    public int? TextWeight
    {
        get => FontCatalog.FindTypeface(TextFont, SelectedText.FontWeight).Weight.ToOpenTypeWeight();
        set
        {
            // Lista odsyła null, gdy po zmianie czcionki wymienia swoje pozycje.
            if (value is { } weight)
                EditText(TextWeight, weight, text => text.FontWeight = weight);
        }
    }

    public string TextColor
    {
        get => SelectedText.Color;
        set => EditText(TextColor, value, text => text.Color = value);
    }

    public TextPlacement TextAlignment
    {
        get => SelectedText.Alignment;
        set => EditText(TextAlignment, value, text => text.Alignment = value);
    }

    public bool CanTextOverflow
    {
        get => SelectedText.CanOverflow;
        set
        {
            EditText(CanTextOverflow, value, text => text.CanOverflow = value);
            OnPropertyChanged(nameof(HasOverflow));
        }
    }

    private TextConfig SelectedText => SelectedItem?.Element.Text ?? new TextConfig();

    /// <summary>Zmienia napis i dopasowuje do niego ramkę, zachowując wielkość pisma i wyrównaną krawędź.</summary>
    private void EditText<T>(T current, T value, Action<TextConfig> assign, [CallerMemberName] string? propertyName = null)
    {
        if (SelectedItem?.Element is not { Text: { } text } element || EqualityComparer<T>.Default.Equals(current, value))
            return;
        var frame = _preview.GetFrame(element);
        var before = new TextLayout(text).Size;
        assign(text);
        var after = new TextLayout(text).Size;
        if (after != before)
        {
            var (width, height) = (frame.Width * after.Width / before.Width, frame.Height * after.Height / before.Height);
            var shift = text.Alignment switch
            {
                TextPlacement.Left => 0,
                TextPlacement.Right => 1,
                _ => 0.5
            };
            element.Frame = (frame with { X = frame.X + (frame.Width - width) * shift, Width = width, Height = height }).Normalize();
        }

        OnPropertyChanged(propertyName);
        NotifyGeometry();
        _changed(false);
    }

    // --- Pokaz slajdów ---

    public IReadOnlyList<Option<int>> SlideUnitOptions { get; } =
        [new(1, "sekund"), new(SecondsPerMinute, "minut"), new(SecondsPerHour, "godzin")];

    public IReadOnlyList<Option<SlideTransition>> TransitionOptions { get; } =
    [
        new(SlideTransition.None, "Brak (od razu)"),
        new(SlideTransition.Fade, "Przenikanie"),
        new(SlideTransition.Push, "Przesuwanie"),
        new(SlideTransition.Cover, "Nasuwanie"),
        new(SlideTransition.Wipe, "Odsłanianie"),
        new(SlideTransition.Zoom, "Przybliżenie"),
        new(SlideTransition.Random, "Losowe")
    ];

    public string Folder
    {
        get => SelectedItem?.Element.Folder ?? "";
        set
        {
            if (value.Trim() == Folder)
                return;
            EditElement(Folder, value, element => element.Folder = value.Trim(), isReloadNeeded: true);
            // Pozycja listy nosi nazwę folderu.
            RebuildItems();
        }
    }

    /// <summary>Czas pokazywania jednego obrazka, w jednostce <see cref="SlideUnit"/>.</summary>
    public double SlideInterval
    {
        get => (SelectedItem?.Element.SlideSeconds ?? 0) / SlideUnit;
        set => EditElement(SlideInterval, value, element => element.SlideSeconds =
            Math.Clamp(value * SlideUnit, WidgetElement.MinSlideSeconds, WidgetElement.MaxSlideSeconds));
    }

    /// <summary>Liczba sekund w wybranej jednostce. Zmiana zachowuje wpisaną liczbę, więc 10 sekund staje się 10 minutami.</summary>
    public int SlideUnit
    {
        get => _slideUnit;
        set
        {
            if (value == _slideUnit || value <= 0)
                return;
            var interval = SlideInterval;
            _slideUnit = value;
            OnPropertyChanged();
            SlideInterval = interval;
            OnPropertyChanged(nameof(SlideInterval));
        }
    }

    public SlideTransition Transition
    {
        get => SelectedItem?.Element.Transition ?? SlideTransition.None;
        set
        {
            if (value == Transition)
                return;
            EditElement(Transition, value, element => element.Transition = value);
            OnPropertyChanged(nameof(HasTransition));
            PreviewTransition();
        }
    }

    public bool HasTransition => Transition != SlideTransition.None;

    public double TransitionSeconds
    {
        get => SelectedItem?.Element.TransitionSeconds ?? 1;
        set
        {
            // Suwak podaje ułamki, których nie widać w polu obok.
            value = Math.Round(value, 1);
            if (value == TransitionSeconds)
                return;
            EditElement(TransitionSeconds, value, element => element.TransitionSeconds = value);
            PreviewTransition();
        }
    }

    // --- Części odtwarzacza ---

    public IReadOnlyList<Option<TextPlacement>> AlignmentOptions { get; } =
    [
        new(TextPlacement.Left, "Do lewej"),
        new(TextPlacement.Center, "Do środka"),
        new(TextPlacement.Right, "Do prawej")
    ];

    public bool IsPartVisible
    {
        get => SelectedPart?.IsVisible ?? true;
        set => EditPart(IsPartVisible, value, part => part.IsVisible = value);
    }

    public bool HasOwnColor
    {
        get => SelectedPart?.Color is not null;
        set
        {
            EditPart(HasOwnColor, value, part => part.Color = value ? _draft.TextColor : null);
            OnPropertyChanged(nameof(PartColor));
        }
    }

    public string PartColor
    {
        get => SelectedPart?.Color ?? _draft.TextColor;
        set
        {
            if (HasOwnColor)
                EditPart(PartColor, value, part => part.Color = value);
        }
    }

    public TextPlacement PartAlignment
    {
        get => SelectedPart?.Alignment ?? TextPlacement.Left;
        set => EditPart(PartAlignment, value, part => part.Alignment = value);
    }

    public double PartRoundingPercent
    {
        get => (SelectedPart?.Rounding ?? 0) * 100;
        set => EditPart(PartRoundingPercent, value, part => part.Rounding = Math.Clamp(value / 100, 0, 1));
    }

    private MediaPart? SelectedPart =>
        SelectedItem?.Part is { } kind ? _preview.GetMediaParts().FirstOrDefault(part => part.Kind == kind) : null;

    private Size WidgetSize => new(_draft.WidthDip, _draft.HeightDip);

    /// <summary>Rozmiar, względem którego liczona jest ramka: widget albo odtwarzacz.</summary>
    public Size GetParentSize(ElementItem item) =>
        item.Part is null ? WidgetSize : ElementLayout.ToRect(_preview.GetFrame(item.Element), WidgetSize).Size;

    public ElementFrame GetFrame(ElementItem item) => item.Part is { } kind
        ? _preview.GetMediaParts().FirstOrDefault(part => part.Kind == kind)?.Frame ?? new ElementFrame(0, 0, 1, 1)
        : _preview.GetFrame(item.Element);

    /// <returns>Przekształcenie współrzędnych rodzica elementu na współrzędne widgeta.</returns>
    public Matrix GetParentMatrix(ElementItem item) =>
        item.Part is null ? Matrix.Identity : ElementLayout.GetMatrix(_preview.GetFrame(item.Element), WidgetSize);

    public bool IsPartShown(ElementItem item) =>
        item.Part is not { } kind || _preview.GetMediaParts().Any(part => part.Kind == kind && part.IsVisible);

    /// <summary>
    /// Czy przeciąganie narożnika ma zachować proporcje. Obrazek, zegar i przyciski byłyby zniekształcone,
    /// a pokaz slajdów i teksty wypełniają każdą ramkę.
    /// </summary>
    public static bool KeepsAspect(ElementItem item) => item.Part is { } kind
        ? kind is MediaPartKind.Cover or MediaPartKind.Previous or MediaPartKind.PlayPause or MediaPartKind.Next
            or MediaPartKind.SeekBack or MediaPartKind.SeekForward
        : item.Element.Kind != ElementKind.Slideshow;

    public void SetFrame(ElementItem item, ElementFrame frame)
    {
        var parent = GetParentSize(item);
        frame = (frame with
        {
            Width = Math.Max(frame.Width, MinSizeDip / parent.Width), Height = Math.Max(frame.Height, MinSizeDip / parent.Height)
        }).Normalize();
        if (item.Part is { } kind)
        {
            FreezePlayer();
            _draft.Media.Parts.Find(part => part.Kind == kind)!.Frame = frame;
        }
        else
        {
            if (IsMedia && item.Element.Kind == ElementKind.Content)
                FreezePlayer();
            item.Element.Frame = frame;
        }

        NotifyGeometry();
        _changed(false);
    }

    public void MoveSelectedBy(double deltaX, double deltaY)
    {
        if (HasSelection)
            MoveSelected(X + deltaX, Y + deltaY);
    }

    /// <summary>Powiększa zaznaczony element względem jego środka.</summary>
    public void ScaleSelected(double factor)
    {
        if (SelectedItem is not { } item)
            return;
        var frame = GetFrame(item);
        var (width, height) = (frame.Width * factor, frame.Height * factor);
        if (width > ElementFrame.MaxSize || height > ElementFrame.MaxSize)
            return;
        SetFrame(item, frame with
        {
            X = frame.X + (frame.Width - width) / 2, Y = frame.Y + (frame.Height - height) / 2, Width = width, Height = height
        });
    }

    // --- Dodawanie i kolejność ---

    /// <summary>Dodaje obrazek z magazynu. Pierwszy wypełnia widget, a kolejne pojawiają się mniejsze na środku.</summary>
    /// <param name="sourceName">Nazwa pliku wybranego przez użytkownika, pokazywana na liście.</param>
    public void AddImage(string fileName, string sourceName, Size imageSize) => AddPicture(
        new WidgetElement { Kind = ElementKind.Image, ImageFileName = fileName, SourceName = sourceName },
        imageSize.Width / imageSize.Height);

    public void AddSlideshow(string folder) =>
        AddPicture(new WidgetElement { Kind = ElementKind.Slideshow, Folder = folder }, aspectRatio: 1);

    [RelayCommand]
    private void AddText()
    {
        var element = new WidgetElement { Kind = ElementKind.Text, Text = new TextConfig() };
        var area = GetShapeBounds();
        area.Inflate(-area.Width * 0.2, -area.Height * 0.4);
        element.Frame = ElementLayout.ToFrame(
            ElementLayout.Fit(new TextLayout(element.Text).AspectRatio, area, isCovering: false), WidgetSize);
        _draft.Elements.Add(element);
        RebuildItems();
        SelectedItem = Items.First(item => item.Element == element);
        _changed(true);
    }

    [RelayCommand]
    private void AddCover() => AddPicture(new WidgetElement { Kind = ElementKind.Cover }, aspectRatio: 1);

    /// <summary>Dopasowuje listę do nowego typu widgeta.</summary>
    public void OnTypeChanged()
    {
        _draft.EnsureContentElement();
        if (!IsMedia)
            _draft.Elements.RemoveAll(element => element.Kind == ElementKind.Cover);
        RebuildItems();
    }

    /// <summary>Automatyczne ramki zależą od kształtu i rozmiaru widgeta.</summary>
    public void NotifyGeometry()
    {
        foreach (var name in (string[])[nameof(X), nameof(Y), nameof(Width), nameof(Height), nameof(Rotation)])
            OnPropertyChanged(name);
        Redrawn?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Powiększa widget do podanego prostokąta we współrzędnych sprzed zmiany; elementy zostają tam, gdzie były.
    /// Wywołujący odpowiada za odświeżenie widoku.
    /// </summary>
    public void ExpandCanvas(Rect area, Size newSize)
    {
        foreach (var element in _draft.Elements)
        {
            if (element.Frame is not { } frame)
                continue;
            var rect = ElementLayout.ToRect(frame, WidgetSize);
            rect.Offset(-area.X, -area.Y);
            element.Frame = ElementLayout.ToFrame(rect, newSize, frame.Rotation);
        }
    }

    /// <summary>
    /// Zmienia proporcje ręcznie ułożonego zegara tak jak proporcje jego napisu, żeby inny format lub czcionka
    /// nie były dodatkowo zniekształcone. Szerokość zostaje, więc zegar nie wyjdzie poza widget na boki.
    /// </summary>
    public void AdaptClock(double previousAspectRatio, double aspectRatio)
    {
        if (_draft.Elements.Find(element => element.Kind == ElementKind.Content) is not { Frame: { } frame } clock)
            return;
        var height = frame.Height * previousAspectRatio / aspectRatio;
        clock.Frame = (frame with { Y = frame.Y + (frame.Height - height) / 2, Height = height }).Normalize();
    }

    /// <summary>Zegar innego rodzaju ma zupełnie inne proporcje, więc układamy go od nowa.</summary>
    public void ResetContentFrame()
    {
        if (_draft.Elements.Find(element => element.Kind == ElementKind.Content) is { } content)
            content.Frame = null;
    }

    /// <summary>Od efektu zależy, czy można wskazać elementy należące do tła.</summary>
    public void NotifyEffect()
    {
        OnPropertyChanged(nameof(CanChooseBackground));
        OnPropertyChanged(nameof(IsInBackground));
    }

    private void PreviewTransition() =>
        _preview.Elements.FirstOrDefault(element => element.Config == SelectedItem?.Element)?.Slideshow?.PreviewTransition();

    private void AddPicture(WidgetElement element, double aspectRatio)
    {
        // Pierwszy zostaje ułożony automatycznie, dzięki czemu wypełnia widget także po zmianie jego kształtu.
        if (_draft.Elements.Exists(existing => existing.Kind is not (ElementKind.Content or ElementKind.Text)))
        {
            var area = GetShapeBounds();
            area.Inflate(-area.Width * 0.2, -area.Height * 0.2);
            element.Frame = ElementLayout.ToFrame(ElementLayout.Fit(aspectRatio, area, isCovering: false), WidgetSize);
        }

        // Pod zegarem czy odtwarzaczem, ale nad pozostałymi obrazkami.
        var index = _draft.Elements.FindIndex(existing => existing.Kind == ElementKind.Content);
        _draft.Elements.Insert(index < 0 ? _draft.Elements.Count : index, element);
        RebuildItems();
        SelectedItem = Items.First(item => item.Element == element);
        _changed(true);
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        _draft.Elements.Remove(SelectedItem!.Element);
        SelectedItem = null;
        RebuildItems();
        OnPropertyChanged(nameof(HasOverflow));
        _changed(true);
    }

    private bool CanRemove() => IsElementSelected && SelectedItem!.Element.Kind != ElementKind.Content;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Reorder(1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Reorder(-1);

    private bool CanMoveUp() => IsElementSelected && _draft.Elements.IndexOf(SelectedItem!.Element) < _draft.Elements.Count - 1;
    private bool CanMoveDown() => IsElementSelected && _draft.Elements.IndexOf(SelectedItem!.Element) > 0;

    private void Reorder(int offset)
    {
        var element = SelectedItem!.Element;
        var index = _draft.Elements.IndexOf(element);
        _draft.Elements.RemoveAt(index);
        _draft.Elements.Insert(index + offset, element);
        RebuildItems();
        _changed(false);
    }

    /// <summary>Rozciąga element na cały kształt. Obrazek zachowuje proporcje i odtąd wypełnia też zmieniony kształt.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Fill()
    {
        var item = SelectedItem!;
        if (IsPictureSelected || IsSlideshowSelected)
        {
            item.Element.Frame = null;
            NotifyGeometry();
            _changed(false);
            return;
        }

        var parent = GetParentSize(item);
        var area = item.Part is null ? GetShapeBounds() : new Rect(parent);
        if ((item.Part is not null || IsTextSelected) && GetOriginalAspect(item) is { } aspect)
            area = ElementLayout.Fit(aspect, area, isCovering: !IsTextSelected);
        SetFrame(item, ElementLayout.ToFrame(area, parent));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Center()
    {
        var frame = GetFrame(SelectedItem!);
        SetFrame(SelectedItem!, frame with { X = (1 - frame.Width) / 2, Y = (1 - frame.Height) / 2 });
    }

    /// <summary>Przywraca obrazkowi lub zegarowi jego własne proporcje, bez zmiany szerokości i środka.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreAspect))]
    private void RestoreAspect()
    {
        if (GetOriginalAspect(SelectedItem!) is not { } aspect)
            return;
        var parent = GetParentSize(SelectedItem!);
        var frame = GetFrame(SelectedItem!);
        var height = frame.Width * parent.Width / aspect / parent.Height;
        SetFrame(SelectedItem!, frame with { Y = frame.Y + (frame.Height - height) / 2, Height = height });
    }

    private bool CanRestoreAspect() => IsPictureSelected || IsTextSelected || SelectedItem?.Part == MediaPartKind.Cover
        || (IsContentSelected && _draft.Type == WidgetType.ClockImage);

    [RelayCommand(CanExecute = nameof(IsContentSelected))]
    private void ArrangeAutomatically()
    {
        SelectedItem!.Element.Frame = null;
        _draft.Media.Parts = [];
        _changed(false);
        NotifySelection();
    }

    [RelayCommand]
    private void UseWideLayout() => UseLayout(isWide: true);

    [RelayCommand]
    private void UseTallLayout() => UseLayout(isWide: false);

    private void UseLayout(bool isWide)
    {
        if (_draft.Elements.Find(element => element.Kind == ElementKind.Content) is not { } player)
            return;
        var area = GetShapeBounds();
        area.Inflate(-area.Width * 0.05, -area.Height * 0.05);
        _draft.Media.Parts = MediaLayout.Create(isWide);
        player.Frame = ElementLayout.ToFrame(ElementLayout.Fit(MediaLayout.GetAspectRatio(isWide), area, isCovering: false), WidgetSize);
        _changed(false);
        NotifySelection();
    }

    /// <summary>
    /// Zapisuje układ odtwarzacza, który dotąd był dobierany automatycznie. Bez tego zmiana rozmiaru
    /// mogłaby w trakcie edycji przełączyć go na zupełnie inny.
    /// </summary>
    private void FreezePlayer()
    {
        if (_draft.Media.Parts.Count > 0 || _draft.Elements.Find(element => element.Kind == ElementKind.Content) is not { } player)
            return;
        var parts = _preview.GetMediaParts();
        player.Frame = _preview.GetFrame(player);
        _draft.Media.Parts = [.. parts];
    }

    private Rect GetShapeBounds() => _preview.Shape?.CreateClip(WidgetSize).Bounds ?? new Rect(WidgetSize);

    private double? GetOriginalAspect(ElementItem item) => item.Part is { } kind
        ? kind == MediaPartKind.Cover ? 1 : null
        : _preview.GetAspectRatio(item.Element);

    private Rect GetSelectedRect() =>
        SelectedItem is { } item ? ElementLayout.ToRect(GetFrame(item), GetParentSize(item)) : new Rect(0, 0, 0, 0);

    private void MoveSelected(double x, double y)
    {
        if (SelectedItem is not { } item || (x == X && y == Y))
            return;
        var parent = GetParentSize(item);
        SetFrame(item, GetFrame(item) with { X = x / parent.Width, Y = y / parent.Height });
    }

    private void ResizeSelected(double width, double height)
    {
        if (SelectedItem is not { } item || (width == Width && height == Height))
            return;
        var parent = GetParentSize(item);
        SetFrame(item, GetFrame(item) with { Width = width / parent.Width, Height = height / parent.Height });
    }

    private void EditElement<T>(
        T current, T value, Action<WidgetElement> assign, bool isReloadNeeded = false, [CallerMemberName] string? propertyName = null)
    {
        if (SelectedItem is not { } item || EqualityComparer<T>.Default.Equals(current, value))
            return;
        assign(item.Element);
        OnPropertyChanged(propertyName);
        _changed(isReloadNeeded);
    }

    private void EditPart<T>(T current, T value, Action<MediaPart> assign, [CallerMemberName] string? propertyName = null)
    {
        if (SelectedItem?.Part is not { } kind || EqualityComparer<T>.Default.Equals(current, value))
            return;
        FreezePlayer();
        assign(_draft.Media.Parts.Find(part => part.Kind == kind)!);
        OnPropertyChanged(propertyName);
        _changed(false);
        Redrawn?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedItemChanged(ElementItem? value)
    {
        // Największa jednostka, w której czas jest liczbą całkowitą; potem o jednostce decyduje użytkownik.
        _slideUnit = value?.Element.SlideSeconds is not { } seconds ? 1
            : seconds % SecondsPerHour == 0 ? SecondsPerHour
            : seconds % SecondsPerMinute == 0 ? SecondsPerMinute
            : 1;
        NotifySelection();
    }

    private void NotifySelection()
    {
        // Pusta nazwa odświeża wszystkie pola właściwości naraz.
        OnPropertyChanged(string.Empty);
        Redrawn?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildItems()
    {
        var selected = SelectedItem;
        Items = CreateItems();
        SelectedItem = Items.FirstOrDefault(item => item.Element == selected?.Element && item.Part == selected.Part);
        NotifySelection();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private IReadOnlyList<ElementItem> CreateItems()
    {
        var items = new List<ElementItem>();
        var counts = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var element in _draft.Elements)
        {
            var name = GetName(element);
            var count = counts[name] = counts.GetValueOrDefault(name) + 1;
            // Lista jest od wierzchu, a definicja od spodu.
            items.Insert(0, new ElementItem(element, null, count == 1 ? name : $"{name} ({count})"));
        }

        var player = IsMedia ? items.FindIndex(item => item.Element.Kind == ElementKind.Content) : -1;
        if (player >= 0)
        {
            items.InsertRange(player + 1, Enum.GetValues<MediaPartKind>()
                .Select(kind => new ElementItem(items[player].Element, kind, GetPartName(kind))));
        }

        return items;
    }

    private string GetName(WidgetElement element) => element.Kind switch
    {
        ElementKind.Image => string.IsNullOrWhiteSpace(element.SourceName) ? "Obrazek" : element.SourceName,
        ElementKind.Slideshow => $"Pokaz slajdów: {GetFolderName(element.Folder)}",
        ElementKind.Cover => "Okładka w tle",
        ElementKind.Text => string.IsNullOrWhiteSpace(element.Text?.Value) ? "Tekst" : $"Tekst: {element.Text.Value.ReplaceLineEndings(" ")}",
        _ => GetContentName(_draft.Type)
    };

    private static string GetFolderName(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return "bez folderu";
        // Katalog główny dysku nie ma nazwy.
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return name.Length > 0 ? name : folder;
    }

    private static string GetContentName(WidgetType type) => type switch
    {
        WidgetType.ClockImage => "Zegar",
        WidgetType.NoteList => "Lista",
        WidgetType.Calendar => "Kalendarz",
        _ => "Odtwarzacz"
    };

    private static string GetPartName(MediaPartKind kind) => kind switch
    {
        MediaPartKind.Cover => "Okładka",
        MediaPartKind.Title => "Tytuł",
        MediaPartKind.Artist => "Wykonawca",
        MediaPartKind.Progress => "Postęp",
        MediaPartKind.Previous => "Przycisk: poprzedni",
        MediaPartKind.PlayPause => "Przycisk: odtwórz / wstrzymaj",
        MediaPartKind.SeekBack => "Przycisk: 15 s do tyłu",
        MediaPartKind.SeekForward => "Przycisk: 15 s do przodu",
        MediaPartKind.Volume => "Głośność",
        _ => "Przycisk: następny"
    };
}
