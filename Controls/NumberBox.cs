using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Giorgio.Controls;

/// <summary>
/// Pole liczbowe. Zatwierdza wartość Enterem lub po utracie fokusu, przyjmuje kropkę i przecinek
/// niezależnie od ustawień systemu, a niepoprawny tekst zastępuje poprzednią wartością.
/// </summary>
public sealed class NumberBox : TextBox
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(NumberBox), new FrameworkPropertyMetadata(
            0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (box, _) => ((NumberBox)box).ShowValue())
        {
            DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(NumberBox), new PropertyMetadata(double.MinValue));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(NumberBox), new PropertyMetadata(double.MaxValue));

    public NumberBox()
    {
        VerticalContentAlignment = VerticalAlignment.Center;
        TextAlignment = TextAlignment.Right;
        Padding = new Thickness(4, 3, 4, 3);
        ShowValue();
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Commit();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        SelectAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Zdarzenia nie oznaczamy jako obsłużone, żeby Enter nadal uruchamiał domyślny przycisk okna.
        if (e.Key == Key.Enter)
            Commit();
        base.OnKeyDown(e);
    }

    private void Commit()
    {
        // Bez tego samo przejście przez pole zaokrąglałoby wartość do wyświetlanych miejsc po przecinku.
        if (Text == FormatValue())
            return;

        if (double.TryParse(Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.IsFinite(number))
        {
            SetCurrentValue(ValueProperty, Math.Clamp(number, Minimum, Maximum));
        }

        ShowValue();
    }

    private void ShowValue() => Text = FormatValue();

    private string FormatValue() => Value.ToString("0.##", CultureInfo.CurrentCulture);
}
