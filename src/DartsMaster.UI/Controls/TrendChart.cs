using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using DartsMaster.Application.Statistics;

namespace DartsMaster.UI.Controls;

/// <summary>Trend of a metric as a line with crosshair and value display.</summary>
public sealed class TrendChart : Control
{
    public static readonly StyledProperty<Trend?> TrendProperty = AvaloniaProperty.Register<TrendChart, Trend?>(nameof(Trend));

    public static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(Line));

    public static readonly StyledProperty<IBrush?> SurfaceProperty = AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(Surface));

    public static readonly StyledProperty<IBrush?> TextProperty = AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(Text));

    public static readonly StyledProperty<IBrush?> MutedProperty = AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(Muted));

    public static readonly StyledProperty<IBrush?> GridLineProperty = AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(GridLine));

    private const double Left = 58;
    private const double Right = 16;
    private const double Top = 26;
    private const double Bottom = 24;
    private int? _hover;

    static TrendChart() => AffectsRender<TrendChart>(TrendProperty, LineProperty, SurfaceProperty, TextProperty, MutedProperty, GridLineProperty);

    /// <summary>Time runs from left to right in every language.</summary>
    public TrendChart() => FlowDirection = FlowDirection.LeftToRight;

    public Trend? Trend
    {
        get => GetValue(TrendProperty);
        set => SetValue(TrendProperty, value);
    }

    public IBrush? Line
    {
        get => GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public IBrush? Surface
    {
        get => GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    public IBrush? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IBrush? Muted
    {
        get => GetValue(MutedProperty);
        set => SetValue(MutedProperty, value);
    }

    public IBrush? GridLine
    {
        get => GetValue(GridLineProperty);
        set => SetValue(GridLineProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        // Transparent surface so that the pointer is detected everywhere.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Trend is not { Points.Count: > 0 } trend || Bounds.Width < Left + Right + 20)
        {
            return;
        }

        var (min, max, step) = Scale(trend);
        for (var value = min; value <= max + (step / 2); value += step)
        {
            var y = Y(value, min, max);
            context.DrawLine(new Pen(GridLine), new Point(Left, y), new Point(Bounds.Width - Right, y));
            var label = Label(Texts.Number(value, trend.Format), Muted, 11);
            context.DrawText(label, new Point(Left - label.Width - 8, y - (label.Height / 2)));
        }

        var points = trend.Points.Select((p, i) => new Point(X(i), Y(p.Value, min, max))).ToList();
        DrawDate(context, 0);
        if (points.Count > 1)
        {
            DrawDate(context, points.Count - 1);
        }

        if (_hover is { } index && index < points.Count)
        {
            context.DrawLine(new Pen(Muted), new Point(points[index].X, Top), new Point(points[index].X, Bounds.Height - Bottom));
        }

        var pen = new Pen(Line, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        for (var i = 1; i < points.Count; i++)
        {
            context.DrawLine(pen, points[i - 1], points[i]);
        }

        // If the points are too close together, only mark the last and the selected one.
        var hasSpace = (Bounds.Width - Left - Right) / points.Count >= 11;
        for (var i = 0; i < points.Count; i++)
        {
            if (hasSpace || i == points.Count - 1 || i == _hover)
            {
                context.DrawEllipse(Line, new Pen(Surface, 2), points[i], 5, 5);
            }
        }

        var shown = _hover is { } h && h < points.Count ? h : points.Count - 1;
        var text = Label(Texts.Format("{0}:  {1}", Date(trend.Points[shown]), Texts.Number(trend.Points[shown].Value, trend.Format)), Text, 13);
        var x = Math.Clamp(points[shown].X - (text.Width / 2), Left, Math.Max(Left, Bounds.Width - Right - text.Width));
        context.DrawText(text, new Point(x, 2));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Trend is { Points.Count: > 0 } trend)
        {
            var x = e.GetPosition(this).X;
            SetHover(Enumerable.Range(0, trend.Points.Count).MinBy(i => Math.Abs(X(i) - x)));
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(null);
    }

    private static (double Min, double Max, double Step) Scale(Trend trend)
    {
        var low = trend.Points.Min(p => p.Value);
        var high = trend.Points.Max(p => p.Value);
        if (trend.Format == MetricFormat.Integer || high - low < 1e-9)
        {
            low = Math.Min(0, low);
        }

        var range = Math.Max(high - low, trend.Format == MetricFormat.Percent ? 0.1 : 1);
        var raw = range / 3;
        var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 5, 10 }.Select(f => f * power).First(s => s >= raw - 1e-9);
        if (trend.Format == MetricFormat.Integer)
        {
            step = Math.Max(1, step);
        }

        var min = Math.Floor((low / step) + 1e-9) * step;
        var max = Math.Ceiling((high / step) - 1e-9) * step;
        return (min, Math.Max(max, min + step), step);
    }

    private FormattedText Label(string text, IBrush? brush, double size) =>
        new(text, Texts.Culture, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this)), size, brush);

    private static string Date(TrendPoint point) =>
        point.At is { } at ? Texts.Format("{0:g}", at.LocalDateTime) : Texts.Format("{0:d}", point.Day);

    private double X(int index)
    {
        var width = Bounds.Width - Left - Right;
        var points = Trend!.Points;
        if (points[0].At is not null)
        {
            // Single sessions follow each other evenly, no matter how much time has passed in between.
            return points.Count == 1 ? Left + (width / 2) : Left + 6 + ((width - 12) * index / (points.Count - 1));
        }

        var days = points[^1].Day.DayNumber - points[0].Day.DayNumber;
        return days == 0 ? Left + (width / 2) : Left + 6 + ((width - 12) * (points[index].Day.DayNumber - points[0].Day.DayNumber) / days);
    }

    private double Y(double value, double min, double max) =>
        Bounds.Height - Bottom - ((Bounds.Height - Top - Bottom) * (value - min) / (max - min));

    private void DrawDate(DrawingContext context, int index)
    {
        var label = Label(Date(Trend!.Points[index]), Muted, 11);
        var x = Math.Clamp(X(index) - (label.Width / 2), Left, Math.Max(Left, Bounds.Width - Right - label.Width));
        context.DrawText(label, new Point(x, Bounds.Height - Bottom + 6));
    }

    private void SetHover(int? index)
    {
        if (_hover != index)
        {
            _hover = index;
            InvalidateVisual();
        }
    }
}
