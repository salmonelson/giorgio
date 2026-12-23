using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Pozycja na liście animacji.</summary>
public sealed partial class AnimationItem(AnimationConfig config) : ObservableObject
{
    public AnimationConfig Config { get; } = config;

    [ObservableProperty]
    public partial string Name { get; set; } = "";
}

/// <param name="FromStart">Zmieniło się tempo, więc trzeba pokazać całą drogę, a nie sam stan końcowy.</param>
public sealed record AnimationPreview(Guid AnimationId, bool FromStart);

/// <summary>Lista animacji widgeta i ustawienia zaznaczonej.</summary>
public sealed partial class AnimationsEditorViewModel : ObservableObject
{
    private readonly WidgetDefinition _draft;
    private readonly ElementsEditorViewModel _elements;
    private readonly Action _changed;

    /// <param name="changed">Wywoływane po każdej zmianie.</param>
    public AnimationsEditorViewModel(
        WidgetDefinition draft, WidgetViewModel preview, ElementsEditorViewModel elements, Action changed)
    {
        _draft = draft;
        _elements = elements;
        _changed = changed;
        Motion = new MotionEditorViewModel(draft, preview, changed);
        Items = [.. draft.Animations.Select(animation => new AnimationItem(animation))];
        OnElementsChanged();
        elements.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ElementsEditorViewModel.Items))
                OnElementsChanged();
        };
        elements.Redrawn += (_, _) => Motion.Sync();
        SelectedItem = Items.FirstOrDefault();
    }

    /// <summary>Podgląd ma pokazać animację.</summary>
    public event EventHandler<AnimationPreview>? PreviewRequested;

    public ObservableCollection<AnimationItem> Items { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
    public partial AnimationItem? SelectedItem { get; set; }

    /// <summary>Ścieżka zaznaczonej animacji ruchu.</summary>
    public MotionEditorViewModel Motion { get; }

    public bool HasSelection => Selected is not null;
    public bool IsClick => Selected?.Trigger == AnimationTrigger.Click;
    public bool IsWidgetEffect => Selected?.Kind == AnimationKind.WidgetEffect;
    public bool HasStrength => IsWidgetEffect && Effect != ImageEffect.None;
    public bool IsMotion => Selected?.Kind == AnimationKind.Motion;
    public bool IsElementChange => Selected?.Kind == AnimationKind.ElementChange;
    public bool HasElement => IsMotion || IsElementChange;
    public bool IsOpacity => IsElementChange && Change == ElementChange.Opacity;
    public bool IsBlur => IsElementChange && Change == ElementChange.Blur;
    public bool IsScale => IsElementChange && Change == ElementChange.Scale;
    public bool IsRotation => IsElementChange && Change == ElementChange.Rotation;

    public IReadOnlyList<Option<AnimationTrigger>> TriggerOptions { get; } =
        [new(AnimationTrigger.Hover, "Najechanie myszą"), new(AnimationTrigger.Click, "Kliknięcie")];

    public IReadOnlyList<Option<AnimationKind>> KindOptions { get; } =
    [
        new(AnimationKind.WidgetEffect, "Efekt widgeta"),
        new(AnimationKind.Motion, "Ruch elementu"),
        new(AnimationKind.ElementChange, "Efekt na elemencie")
    ];

    public IReadOnlyList<Option<ImageEffect>> EffectOptions { get; } =
    [
        new(ImageEffect.None, "Zanik obecnego efektu"),
        new(ImageEffect.Blur, "Rozmycie"),
        new(ImageEffect.Pixelate, "Pikselizacja"),
        new(ImageEffect.FrostedGlass, "Zamglone szkło"),
        new(ImageEffect.LiquidGlass, "Płynne szkło")
    ];

    public IReadOnlyList<Option<ElementChange>> ChangeOptions { get; } =
    [
        new(ElementChange.Opacity, "Przezroczystość"),
        new(ElementChange.Blur, "Rozmycie"),
        new(ElementChange.Scale, "Zmiana wielkości"),
        new(ElementChange.Rotation, "Obrót")
    ];

    [ObservableProperty]
    public partial IReadOnlyList<Option<Guid>> ElementOptions { get; private set; } = [];

    public AnimationTrigger Trigger
    {
        get => Selected?.Trigger ?? default;
        set => Edit(Trigger, value, animation => animation.Trigger = value);
    }

    public AnimationKind Kind
    {
        get => Selected?.Kind ?? default;
        set => Edit(Kind, value, animation => animation.Kind = value);
    }

    public double DurationSeconds
    {
        get => Selected?.DurationSeconds ?? AnimationConfig.MinDurationSeconds;
        // Suwak podaje ułamki, których nie widać w polu obok.
        set => Edit(DurationSeconds, Math.Round(value, 1), animation => animation.DurationSeconds =
            Math.Clamp(Math.Round(value, 1), AnimationConfig.MinDurationSeconds, AnimationConfig.MaxDurationSeconds));
    }

    public EasingCurve Curve
    {
        get => Selected?.Curve ?? EasingCurve.Smooth;
        set => Edit(Curve, value, animation => animation.Curve = value);
    }

    public EasingCurve ReturnCurve
    {
        get => Selected?.ReturnCurve ?? EasingCurve.Smooth;
        set => Edit(ReturnCurve, value, animation => animation.ReturnCurve = value);
    }

    public bool HasSameCurves
    {
        get => Selected?.HasSameCurves ?? true;
        set => Edit(HasSameCurves, value, animation =>
        {
            animation.HasSameCurves = value;
            // Osobna krzywa powrotu zaczyna od dotychczasowego tempa.
            if (!value)
                animation.ReturnCurve = animation.Curve;
        });
    }

    public bool HasReturnCurve => !HasSameCurves;
    public string CurveLabel => HasSameCurves ? "Tempo" : "Tempo tam";

    public double HoldSeconds
    {
        get => Selected?.HoldSeconds ?? 0;
        set => Edit(HoldSeconds, value, animation => animation.HoldSeconds =
            Math.Clamp(value, AnimationConfig.MinHoldSeconds, AnimationConfig.MaxHoldSeconds), isPreviewed: false);
    }

    public ImageEffect Effect
    {
        get => Selected?.Effect ?? default;
        set => Edit(Effect, value, animation => animation.Effect = value);
    }

    public double EffectStrengthPercent
    {
        get => (Selected?.EffectStrength ?? 0) * 100;
        set => Edit(EffectStrengthPercent, value, animation => animation.EffectStrength = Math.Clamp(value / 100, 0, 1));
    }

    public Guid? ElementId
    {
        get => Selected?.ElementId;
        set
        {
            // Lista odsyła null, gdy zmieniają się jej pozycje.
            if (value is not null)
                Edit(ElementId, value, animation => animation.ElementId = value);
        }
    }

    public ElementChange Change
    {
        get => Selected?.Change ?? default;
        set => Edit(Change, value, animation => animation.Change = value);
    }

    public double TargetOpacityPercent
    {
        get => (Selected?.TargetOpacity ?? 0) * 100;
        set => Edit(TargetOpacityPercent, value, animation => animation.TargetOpacity = Math.Clamp(value / 100, 0, 1));
    }

    public double BlurStrengthPercent
    {
        get => (Selected?.BlurStrength ?? 0) * 100;
        set => Edit(BlurStrengthPercent, value, animation => animation.BlurStrength = Math.Clamp(value / 100, 0, 1));
    }

    public double TargetScalePercent
    {
        get => (Selected?.TargetScale ?? 1) * 100;
        set => Edit(TargetScalePercent, value, animation =>
            animation.TargetScale = Math.Clamp(value / 100, 0, AnimationConfig.MaxScale));
    }

    public double RotationDegrees
    {
        get => Selected?.RotationDegrees ?? 0;
        set => Edit(RotationDegrees, value, animation => animation.RotationDegrees =
            Math.Clamp(value, -AnimationConfig.MaxRotation, AnimationConfig.MaxRotation));
    }

    private AnimationConfig? Selected => SelectedItem?.Config;

    /// <summary>Zachowuje długość ścieżek, gdy widget powiększa się bez skalowania zawartości.</summary>
    public void ExpandCanvas(Size newSize)
    {
        var scale = new Matrix(_draft.WidthDip / newSize.Width, 0, 0, _draft.HeightDip / newSize.Height, 0, 0);
        foreach (var animation in _draft.Animations.Where(animation => animation.Kind == AnimationKind.Motion))
        {
            if (MotionPath.Parse(animation.PathData) is { } outline
                && EditablePath.FromGeometry(outline, scale, isClosed: false) is { } path)
                animation.PathData = path.ToPathData();
        }
    }

    [RelayCommand]
    private void Add()
    {
        var animation = new AnimationConfig { ElementId = GetDefaultElement() };
        var item = new AnimationItem(animation) { Name = GetName(animation) };
        _draft.Animations.Add(animation);
        Items.Add(item);
        SelectedItem = item;
        _changed();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Remove()
    {
        var item = SelectedItem!;
        var index = Items.IndexOf(item);
        _draft.Animations.Remove(item.Config);
        Items.Remove(item);
        SelectedItem = Items.ElementAtOrDefault(Math.Min(index, Items.Count - 1));
        _changed();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Play() => PreviewRequested?.Invoke(this, new AnimationPreview(SelectedItem!.Config.Id, FromStart: true));

    [RelayCommand]
    private void ResetPath() => Motion.ResetPath();

    private void Edit<T>(
        T current, T value, Action<AnimationConfig> assign, bool isPreviewed = true, [CallerMemberName] string? propertyName = null)
    {
        if (Selected is not { } animation || EqualityComparer<T>.Default.Equals(current, value))
            return;
        assign(animation);
        SelectedItem!.Name = GetName(animation);
        // Od każdego pola zależy widoczność innych; pusta nazwa odświeża wszystkie.
        OnPropertyChanged(string.Empty);
        ShowMotion();
        _changed();
        if (isPreviewed)
        {
            PreviewRequested?.Invoke(this, new AnimationPreview(animation.Id, FromStart: propertyName
                is nameof(DurationSeconds) or nameof(Curve) or nameof(ReturnCurve) or nameof(HasSameCurves)));
        }
    }

    partial void OnSelectedItemChanged(AnimationItem? value)
    {
        OnPropertyChanged(string.Empty);
        ShowMotion();
    }

    private void ShowMotion() => Motion.Show(IsMotion ? Selected : null);

    private void OnElementsChanged()
    {
        // Animacja usuniętego elementu nie ma czego poruszać.
        foreach (var item in Items.ToList())
        {
            var animation = item.Config;
            if (animation.ElementId is { } id && !_draft.Elements.Exists(element => element.Id == id))
            {
                animation.ElementId = null;
                if (animation.Kind != AnimationKind.WidgetEffect)
                {
                    _draft.Animations.Remove(animation);
                    Items.Remove(item);
                    continue;
                }
            }

            animation.ElementId ??= GetDefaultElement();
        }

        ElementOptions = [.. _elements.Items.Where(item => item.Part is null)
            .Select(item => new Option<Guid>(item.Element.Id, item.Name))];
        foreach (var item in Items)
            item.Name = GetName(item.Config);
        SelectedItem = Items.Contains(SelectedItem!) ? SelectedItem : Items.FirstOrDefault();
        OnPropertyChanged(nameof(ElementId));
        ShowMotion();
    }

    private Guid? GetDefaultElement() => _elements.Items.FirstOrDefault(item => item.Part is null)?.Element.Id;

    private string GetName(AnimationConfig animation)
    {
        var trigger = animation.Trigger == AnimationTrigger.Hover ? "Najechanie" : "Kliknięcie";
        var element = ElementOptions.FirstOrDefault(option => option.Value == animation.ElementId)?.Label ?? "brak elementu";
        var description = animation.Kind switch
        {
            AnimationKind.WidgetEffect => EffectOptions.First(option => option.Value == animation.Effect).Label.ToLowerInvariant(),
            AnimationKind.Motion => $"ruch ({element})",
            _ => $"{ChangeOptions.First(option => option.Value == animation.Change).Label.ToLowerInvariant()} ({element})"
        };
        return $"{trigger}: {description}";
    }
}
