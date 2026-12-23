using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Giorgio.Services;
using Giorgio.ViewModels;
using Giorgio.Views;

namespace Giorgio.Controls;

/// <summary>Kolor z palety, z pola wyboru, z ekranu albo wpisany jako #AARRGGBB.</summary>
public partial class ColorField : UserControl
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(ColorField), new PropertyMetadata(""));

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(string), typeof(ColorField), new FrameworkPropertyMetadata(
            "#FFFFFFFF", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (field, _) => ((ColorField)field).OnColorChanged()));

    public static readonly DependencyProperty PickerColorProperty = DependencyProperty.Register(
        nameof(PickerColor), typeof(Color), typeof(ColorField), new PropertyMetadata(
            Colors.White, (field, _) => ((ColorField)field).OnPickerColorChanged()));

    public static readonly DependencyProperty SwatchProperty = DependencyProperty.Register(
        nameof(Swatch), typeof(Brush), typeof(ColorField), new PropertyMetadata(Brushes.White));

    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(
        nameof(Palette), typeof(ColorPaletteViewModel), typeof(ColorField));

    public ColorField() => InitializeComponent();

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Color
    {
        get => (string)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>Ten sam kolor dla pola wyboru; przy niepoprawnym tekście zostaje ostatni poprawny.</summary>
    public Color PickerColor
    {
        get => (Color)GetValue(PickerColorProperty);
        set => SetValue(PickerColorProperty, value);
    }

    public Brush Swatch
    {
        get => (Brush)GetValue(SwatchProperty);
        private set => SetValue(SwatchProperty, value);
    }

    /// <summary>Podpowiadane kolory; wspólne dla wszystkich pól.</summary>
    public ColorPaletteViewModel? Palette
    {
        get => (ColorPaletteViewModel?)GetValue(PaletteProperty);
        set => SetValue(PaletteProperty, value);
    }

    private void OnColorChanged()
    {
        var parsed = BrushParser.TryParse(Color);
        Swatch = BrushParser.Parse(Color, Colors.Transparent);
        InvalidText.Visibility = parsed is null ? Visibility.Visible : Visibility.Collapsed;
        if (parsed is { } color)
            SetCurrentValue(PickerColorProperty, color);
    }

    private void OnPickerColorChanged()
    {
        // Zapis „red” i „#FFFF0000” to ten sam kolor; nie podmieniamy tekstu wpisywanego przez użytkownika.
        if (BrushParser.TryParse(Color) != PickerColor)
            SetCurrentValue(ColorProperty, PickerColor.ToString());
    }

    private void OnPresetClick(object sender, RoutedEventArgs e) =>
        SetCurrentValue(ColorProperty, (string)((FrameworkElement)sender).DataContext);

    private async void OnPickFromScreenClick(object sender, RoutedEventArgs e)
    {
        if (await ScreenColorPicker.PickAsync() is { } color)
            SetCurrentValue(ColorProperty, color.ToString());
    }
}
