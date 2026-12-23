using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Giorgio.Controls;

/// <summary>Zawijany tekst, przez który po odhaczeniu przejeżdża kreska, wiersz po wierszu.</summary>
public sealed class StrikeText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StrikeText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((StrikeText)d)._text = null));

    public static readonly DependencyProperty IsStruckProperty = DependencyProperty.Register(
        nameof(IsStruck), typeof(bool), typeof(StrikeText), new PropertyMetadata(false, (d, _) => ((StrikeText)d).OnIsStruckChanged()));

    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(StrikeText), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double StruckOpacity = 0.55;

    /// <summary>Wysokość kreski w wierszu: mniej więcej środek małych liter.</summary>
    private const double StrikePosition = 0.56;

    private FormattedText? _text;
    private List<Rect>? _lines;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsStruck
    {
        get => (bool)GetValue(IsStruckProperty);
        set => SetValue(IsStruckProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = GetText(availableSize.Width);
        return new Size(Math.Min(availableSize.Width, text.Width), text.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        GetText(finalSize.Width);
        return finalSize;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != TextElement.FontFamilyProperty && e.Property != TextElement.FontSizeProperty && e.Property != TextElement.ForegroundProperty)
            return;
        _text = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        var text = GetText(RenderSize.Width);
        var progress = (double)GetValue(ProgressProperty);
        context.PushOpacity(1 - (1 - StruckOpacity) * progress);
        context.DrawText(text, default);
        if (progress > 0)
            DrawStrike(context, progress);
        context.Pop();
    }

    private void DrawStrike(DrawingContext context, double progress)
    {
        _lines ??= FindLines(GetText(RenderSize.Width), Text);
        var size = TextElement.GetFontSize(this);
        var pen = new Pen(TextElement.GetForeground(this), Math.Max(1, size / 10)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var remaining = _lines.Sum(line => line.Width) * progress;
        foreach (var line in _lines)
        {
            if (remaining <= 0)
                break;
            var y = line.Top + line.Height * StrikePosition;
            context.DrawLine(pen, new Point(line.Left, y), new Point(line.Left + Math.Min(remaining, line.Width), y));
            remaining -= line.Width;
        }
    }

    private void OnIsStruckChanged()
    {
        var target = IsStruck ? 1.0 : 0.0;
        if (!IsLoaded)
        {
            // Stan zapisany wcześniej pokazujemy od razu; animacja należy do kliknięcia.
            BeginAnimation(ProgressProperty, null);
            SetValue(ProgressProperty, target);
            return;
        }

        BeginAnimation(ProgressProperty, new DoubleAnimation(target, NoteListView.StrikeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private FormattedText GetText(double width)
    {
        if (_text is null)
        {
            _text = new FormattedText(
                Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                TextElement.GetFontSize(this), TextElement.GetForeground(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            _lines = null;
        }

        // Zero oznacza dla FormattedText brak ograniczenia szerokości.
        var limit = double.IsInfinity(width) ? 0 : Math.Max(1, width);
        if (_text.MaxTextWidth != limit)
        {
            _text.MaxTextWidth = limit;
            _lines = null;
        }

        return _text;
    }

    /// <summary>FormattedText nie podaje podziału na wiersze, więc odczytujemy go z położenia znaków.</summary>
    private static List<Rect> FindLines(FormattedText text, string content)
    {
        var lines = new List<Rect>();
        for (var i = 0; i < content.Length; i++)
        {
            if (char.IsWhiteSpace(content[i]) || text.BuildHighlightGeometry(default, i, 1) is not { } geometry || geometry.Bounds.IsEmpty)
                continue;
            var bounds = geometry.Bounds;
            if (lines.Count > 0 && Math.Abs(lines[^1].Top - bounds.Top) < bounds.Height / 2)
                lines[^1] = Rect.Union(lines[^1], bounds);
            else
                lines.Add(bounds);
        }

        return lines;
    }
}
