using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Giorgio.Models;

namespace Giorgio.Services;

/// <summary>Wygląd zegara. Wypełnia całą podaną ramkę, więc rozciąga się razem z nią.</summary>
public abstract class ClockFace
{
    protected const string DefaultFormat = "HH:mm";

    /// <summary>Proporcje, przy których zegar nie jest zniekształcony (szerokość / wysokość).</summary>
    public abstract double AspectRatio { get; }

    public static ClockFace Create(ClockConfig config) =>
        config.Style == ClockStyle.Analog ? new AnalogClockFace(config) : new DigitalClockFace(config);

    public static bool IsValidFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
            return false;
        try
        {
            return !string.IsNullOrWhiteSpace(DateTime.Now.ToString(format, CultureInfo.CurrentCulture));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Miejsce w kształcie widgeta, dopóki użytkownik nie ułoży zegara sam.</summary>
    public abstract Rect Arrange(Geometry shape);

    /// <returns>Opis tego, co widać o danej porze. Zegar odrysowujemy tylko wtedy, gdy się on zmieni.</returns>
    public abstract string GetState(DateTime time);

    public abstract void Draw(DrawingContext context, Size size, DateTime time);
}

/// <summary>Godzina lub data zapisana cyframi.</summary>
/// <remarks>
/// Wymiary napisu są stałe: każda cyfra ma pole tej samej szerokości, a nazwy miesięcy i dni miejsce na najdłuższą.
/// Dzięki temu zegar nie zmienia proporcji i nie skacze na boki, gdy mija czas.
/// </remarks>
public sealed class DigitalClockFace : ClockFace
{
    private readonly string _format;
    private readonly Brush _brush;
    private readonly Typeface _typeface;
    private readonly Dictionary<string, TextOutline> _parts = [];
    private readonly double _digitWidth;
    private readonly double _width;
    private readonly double _lineHeight;
    private readonly double _top;
    private readonly double _height;

    public DigitalClockFace(ClockConfig config)
    {
        _format = IsValidFormat(config.Format) ? config.Format : DefaultFormat;
        _brush = BrushParser.Parse(config.Color, Colors.White);
        _typeface = FontCatalog.FindTypeface(config.FontFamily, config.FontWeight);

        foreach (var digit in "0123456789")
            _digitWidth = Math.Max(_digitWidth, GetPart(digit.ToString()).Width);
        _width = GetSampleTimes().Max(time => Measure(Format(time)));
        _lineHeight = _parts["0"].LineHeight;

        var ink = _parts.Values.Aggregate(Rect.Empty, (bounds, part) => Rect.Union(bounds, part.Ink));
        (_top, _height) = ink.IsEmpty || ink.Height <= 0 ? (0, _lineHeight) : (ink.Y, ink.Height);
        // Format złożony z samych odstępów nie ma szerokości, a ramka musi ją mieć.
        _width = Math.Max(_width, 1);
    }

    public override double AspectRatio => _width / _height;

    /// <summary>
    /// Ramka obejmująca same cyfry, w miejscu, które zajmują, gdy cały wiersz (z odstępem nad i pod nimi)
    /// jest wpisany w podany obszar.
    /// </summary>
    /// <param name="isInkCentered">Wyśrodkowuje cyfry, a nie wiersz.</param>
    public Rect FitLine(Rect area, bool isInkCentered)
    {
        var scale = Math.Min(area.Width / _width, area.Height / _lineHeight);
        var (width, height) = (_width * scale, _height * scale);
        var top = isInkCentered ? (area.Height - height) / 2 : (area.Height - _lineHeight * scale) / 2 + _top * scale;
        return new Rect(area.X + (area.Width - width) / 2, area.Y + top, width, height);
    }

    public override Rect Arrange(Geometry shape)
    {
        var area = shape.Bounds;
        area.Inflate(-area.Width * 0.04, -area.Height * 0.04);
        // W gwieździe czy sercu cyfry sięgające boków byłyby obcięte.
        return ElementLayout.GetLargestFit(
            shape, FitLine(area, isInkCentered: true), largestScale: 1, box => new RectangleGeometry(box));
    }

    public override string GetState(DateTime time) => Format(time);

    public override void Draw(DrawingContext context, Size size, DateTime time)
    {
        var text = Format(time);
        var scaleY = size.Height / _height;
        context.PushTransform(new MatrixTransform(size.Width / _width, 0, 0, scaleY, 0, -_top * scaleY));
        var x = (_width - Measure(text)) / 2;
        foreach (var name in Split(text))
        {
            var part = GetPart(name);
            var width = GetWidth(name);
            context.PushTransform(new TranslateTransform(x + (width - part.Width) / 2, 0));
            context.DrawGeometry(_brush, null, part.Outline);
            context.Pop();
            x += width;
        }

        context.Pop();
    }

    private string Format(DateTime time) => time.ToString(_format, CultureInfo.CurrentCulture);

    private double Measure(string text) => Split(text).Sum(GetWidth);

    private double GetWidth(string part) => IsDigit(part) ? _digitWidth : GetPart(part).Width;

    private static bool IsDigit(string part) => part.Length == 1 && char.IsAsciiDigit(part[0]);

    private TextOutline GetPart(string text) =>
        _parts.TryGetValue(text, out var part) ? part : _parts[text] = TextOutline.Create(text, _typeface);

    /// <summary>Każda cyfra osobno, a pozostałe znaki razem, bo w pismach odręcznych litery się łączą.</summary>
    private static IEnumerable<string> Split(string text)
    {
        for (var start = 0; start < text.Length;)
        {
            var end = start + 1;
            if (!char.IsAsciiDigit(text[start]))
            {
                while (end < text.Length && !char.IsAsciiDigit(text[end]))
                    end++;
            }

            yield return text[start..end];
            start = end;
        }
    }

    /// <summary>Chwile, w których występują wszystkie miesiące, dni tygodnia i pory dnia, zawsze z dwucyfrowymi liczbami.</summary>
    private static IEnumerable<DateTime> GetSampleTimes() =>
        from month in Enumerable.Range(1, 12)
        from day in Enumerable.Range(21, 7)
        from hour in (int[])[10, 22]
        select new DateTime(DateTime.Now.Year, month, day, hour, 58, 58);
}

/// <summary>Tarcza ze wskazówkami. W rozciągniętej ramce jest elipsą, ale grubości linii i cyfry się nie zniekształcają.</summary>
public sealed class AnalogClockFace : ClockFace
{
    /// <summary>Na mniejszej tarczy kreski minut zlewałyby się w obwódkę.</summary>
    private const double MinRadiusForMinutes = 45;
    private static readonly string[] RomanNumbers =
        ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII"];

    private readonly Brush _brush;
    private readonly Brush _marksBrush;
    private readonly Brush _secondHandBrush;
    private readonly DialMarks _marks;
    private readonly bool _hasSecondHand;
    private readonly IReadOnlyList<TextOutline> _numbers = [];

    public AnalogClockFace(ClockConfig config)
    {
        _brush = BrushParser.Parse(config.Color, Colors.White);
        _marksBrush = config.MarksColor is { } color ? BrushParser.Parse(color, Colors.White) : _brush;
        _secondHandBrush = BrushParser.Parse(config.SecondHandColor, Colors.Orange);
        _marks = config.DialMarks;
        _hasSecondHand = config.HasSecondHand;
        if (_marks is not (DialMarks.Numbers or DialMarks.RomanNumbers))
            return;

        var typeface = FontCatalog.FindTypeface(config.FontFamily, config.FontWeight);
        _numbers = [.. Enumerable.Range(1, 12).Select(hour => TextOutline.Create(
            _marks == DialMarks.Numbers ? hour.ToString(CultureInfo.InvariantCulture) : RomanNumbers[hour - 1], typeface))];
    }

    public override double AspectRatio => 1;

    public override Rect Arrange(Geometry shape) => ElementLayout.GetLargestFit(
        shape, ElementLayout.Fit(AspectRatio, shape.Bounds, isCovering: false), largestScale: 0.96, area => new EllipseGeometry(area));

    public override string GetState(DateTime time) =>
        time.ToString(_hasSecondHand ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);

    public override void Draw(DrawingContext context, Size size, DateTime time)
    {
        var (radiusX, radiusY) = (size.Width / 2, size.Height / 2);
        var radius = Math.Min(radiusX, radiusY);

        // Kąt jako część obrotu, a odległość jako część promienia.
        Point At(double turn, double distance)
        {
            var (sin, cos) = Math.SinCos(turn * 2 * Math.PI);
            return new Point(radiusX + radiusX * distance * sin, radiusY - radiusY * distance * cos);
        }

        void DrawHand(double turn, double length, double tail, double thickness, Brush brush) =>
            context.DrawLine(CreatePen(brush, thickness * radius), At(turn, -tail), At(turn, length));

        DrawMarks(context, radius, At);

        var second = _hasSecondHand ? time.Second : 0;
        var minute = time.Minute + second / 60.0;
        DrawHand((time.Hour % 12 + minute / 60) / 12, 0.5, 0.1, 0.075, _brush);
        DrawHand(minute / 60, 0.76, 0.1, 0.05, _brush);
        if (_hasSecondHand)
            DrawHand(second / 60.0, 0.84, 0.2, 0.02, _secondHandBrush);
        var hub = radius * 0.06;
        context.DrawEllipse(_hasSecondHand ? _secondHandBrush : _brush, null, At(0, 0), hub, hub);
    }

    private void DrawMarks(DrawingContext context, double radius, Func<double, double, Point> at)
    {
        if (_marks == DialMarks.None)
            return;

        var hourPen = CreatePen(_marksBrush, radius * 0.04);
        var minutePen = CreatePen(_marksBrush, radius * 0.014);
        for (var minute = 0; minute < 60; minute++)
        {
            var turn = minute / 60.0;
            if (minute % 5 == 0 && _numbers.Count == 0)
                context.DrawLine(hourPen, at(turn, 0.84), at(turn, 0.96));
            else if (radius >= MinRadiusForMinutes)
                context.DrawLine(minutePen, at(turn, 0.94), at(turn, 0.985));
        }

        if (_numbers.Count == 0)
            return;

        // Jedna skala dla wszystkich, żeby „I” nie było większe od „VIII”.
        var tallest = _numbers.Max(number => number.Ink.Height);
        var widest = _numbers.Max(number => number.Ink.Width);
        var scale = radius * Math.Min(0.2 / tallest, 0.32 / widest);
        for (var hour = 1; hour <= 12; hour++)
        {
            var number = _numbers[hour - 1];
            var center = at(hour / 12.0, 0.76);
            var ink = number.Ink;
            context.PushTransform(new MatrixTransform(scale, 0, 0, scale,
                center.X - (ink.X + ink.Width / 2) * scale, center.Y - (ink.Y + ink.Height / 2) * scale));
            context.DrawGeometry(_marksBrush, null, number.Outline);
            context.Pop();
        }
    }

    private static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
}

/// <summary>Kontur napisu, od lewego górnego rogu wiersza.</summary>
/// <param name="Width">Szerokość razem z odstępami po bokach.</param>
/// <param name="LineHeight">Wysokość wiersza.</param>
internal sealed record TextOutline(Geometry Outline, double Width, double LineHeight)
{
    /// <summary>Prostokąt opisany na tym, co naprawdę widać.</summary>
    public Rect Ink { get; } = Outline.Bounds;

    public static TextOutline Create(string text, Typeface typeface)
    {
        const double fontSize = 100;
        var formatted = new FormattedText(
            text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, fontSize, Brushes.Black, pixelsPerDip: 1);
        var outline = formatted.BuildGeometry(default) ?? Geometry.Empty;
        outline.Freeze();
        return new TextOutline(outline, formatted.WidthIncludingTrailingWhitespace, formatted.Height);
    }
}
