using System.Windows;
using System.Windows.Controls;
using Giorgio.Models;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Wybór tempa animacji: gotowe ustawienia obok krzywej, którą można dowolnie zmienić.</summary>
public partial class EasingField : UserControl
{
    private static readonly IReadOnlyList<Option<EasingCurve>> Presets =
    [
        new(EasingCurve.Smooth, "Płynnie"),
        new(EasingCurve.Linear, "Równomiernie"),
        new(EasingCurve.SlowStart, "Wolny początek"),
        new(EasingCurve.SlowEnd, "Wolny koniec"),
        new(EasingCurve.Overshoot, "Sprężyście")
    ];

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(EasingField), new PropertyMetadata(""));

    public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(
        nameof(Curve), typeof(EasingCurve), typeof(EasingField), new FrameworkPropertyMetadata(
            EasingCurve.Smooth, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (field, _) => ((EasingField)field).SelectPreset()));

    public EasingField()
    {
        InitializeComponent();
        PresetList.ItemsSource = Presets;
        SelectPreset();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public EasingCurve Curve
    {
        get => (EasingCurve)GetValue(CurveProperty);
        set => SetValue(CurveProperty, value);
    }

    /// <summary>Zaznacza ustawienie równe bieżącej krzywej; przy własnej nie jest zaznaczone żadne.</summary>
    private void SelectPreset() => PresetList.SelectedItem = Presets.FirstOrDefault(preset => preset.Value == Curve);

    private void OnPresetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (PresetList.SelectedItem is Option<EasingCurve> preset)
            SetCurrentValue(CurveProperty, preset.Value);
    }
}
