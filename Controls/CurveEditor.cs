using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.Controls;

/// <summary>Wykres tempa animacji z dwoma uchwytami do przeciągania: w prawo płynie czas, w górę postępuje zmiana.</summary>
public sealed class CurveEditor : FrameworkElement
{
    private const double HandleRadius = 6;
    private const double Inset = 8;

    private static readonly Brush AccentBrush = BrushParser.Parse("#FF1A73E8", Colors.Blue);
    private static readonly Brush BoxBrush = BrushParser.Parse("#FFF1F3F4", Colors.WhiteSmoke);
    private static readonly Pen CurvePen = CreatePen(AccentBrush, 2.5);
    private static readonly Pen ArmPen = CreatePen(BrushParser.Parse("#FF9AA0A6", Colors.Gray), 1);
    private static readonly Pen FramePen = CreatePen(BrushParser.Parse("#FFC4C7C5", Colors.LightGray), 1);

    public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(
        nameof(Curve), typeof(EasingCurve), typeof(CurveEditor), new FrameworkPropertyMetadata(
            EasingCurve.Smooth, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    private bool? _isFirstDragged;

    public CurveEditor()
    {
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
    }

    public EasingCurve Curve
    {
        get => (EasingCurve)GetValue(CurveProperty);
        set => SetValue(CurveProperty, value);
    }

    protected override void OnRender(DrawingContext context)
    {
        // Wiązanie bez zaznaczonej animacji podaje null.
        if (Curve is not { } curve)
            return;
        // Tło całej kontrolki odbiera mysz także między uchwytami.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var (start, end) = (ToScreen(0, 0), ToScreen(1, 1));
        context.DrawRectangle(BoxBrush, FramePen, new Rect(start, end));

        var (first, second) = (ToScreen(curve.X1, curve.Y1), ToScreen(curve.X2, curve.Y2));
        context.DrawLine(ArmPen, start, first);
        context.DrawLine(ArmPen, end, second);
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            path.BeginFigure(start, isFilled: false, isClosed: false);
            path.BezierTo(first, second, end, isStroked: true, isSmoothJoin: true);
        }

        line.Freeze();
        context.DrawGeometry(null, CurvePen, line);
        context.DrawEllipse(Brushes.White, CurvePen, first, HandleRadius, HandleRadius);
        context.DrawEllipse(Brushes.White, CurvePen, second, HandleRadius, HandleRadius);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Curve is not { } curve || !CaptureMouse())
            return;
        var position = e.GetPosition(this);
        _isFirstDragged = (ToScreen(curve.X1, curve.Y1) - position).Length <= (ToScreen(curve.X2, curve.Y2) - position).Length;
        MoveHandle(_isFirstDragged.Value, position);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isFirstDragged is { } isFirst)
            MoveHandle(isFirst, e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _isFirstDragged = null;
    }

    /// <summary>Ustawia uchwyt w podanym miejscu kontrolki.</summary>
    public void MoveHandle(bool isFirst, Point position)
    {
        var x = Math.Round((position.X - Inset) / PlotWidth, 2);
        var y = Math.Round(EasingCurve.MaxY - (position.Y - Inset) / PlotHeight * (EasingCurve.MaxY - EasingCurve.MinY), 2);
        SetCurrentValue(CurveProperty, (isFirst ? Curve with { X1 = x, Y1 = y } : Curve with { X2 = x, Y2 = y }).Limit());
    }

    private double PlotWidth => Math.Max(1, ActualWidth - 2 * Inset);
    private double PlotHeight => Math.Max(1, ActualHeight - 2 * Inset);

    private Point ToScreen(double x, double y) => new(
        Inset + x * PlotWidth, Inset + (EasingCurve.MaxY - y) / (EasingCurve.MaxY - EasingCurve.MinY) * PlotHeight);

    private static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}
