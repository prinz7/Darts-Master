using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DartsMaster.UI.Controls;

/// <summary>Flag of a language. Drawn, because Windows has no flag emojis.</summary>
public sealed class FlagIcon : Control
{
    public static readonly StyledProperty<string?> CodeProperty = AvaloniaProperty.Register<FlagIcon, string?>(nameof(Code));

    private static readonly IBrush White = Brushes.White;
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), 1).ToImmutable();

    static FlagIcon()
    {
        AffectsRender<FlagIcon>(CodeProperty);
        WidthProperty.OverrideDefaultValue<FlagIcon>(24);
        HeightProperty.OverrideDefaultValue<FlagIcon>(16);
    }

    /// <summary>Flags are not mirrored in right-to-left languages.</summary>
    public FlagIcon() => FlowDirection = FlowDirection.LeftToRight;

    /// <summary>Two-letter language code.</summary>
    public string? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        var area = new Rect(0, 0, w, h);
        using (context.PushClip(new RoundedRect(area, 2)))
        {
            switch (Code)
            {
                case "de":
                    context.FillRectangle(Brushes.Black, area);
                    context.FillRectangle(Brush("#dd0000"), new Rect(0, h / 3, w, h / 3));
                    context.FillRectangle(Brush("#ffce00"), new Rect(0, h * 2 / 3, w, h / 3));
                    break;
                case "fr":
                    context.FillRectangle(White, area);
                    context.FillRectangle(Brush("#000091"), new Rect(0, 0, w / 3, h));
                    context.FillRectangle(Brush("#e1000f"), new Rect(w * 2 / 3, 0, w / 3, h));
                    break;
                case "es":
                    context.FillRectangle(Brush("#aa151b"), area);
                    context.FillRectangle(Brush("#f1bf00"), new Rect(0, h / 4, w, h / 2));
                    break;
                case "it":
                    context.FillRectangle(White, area);
                    context.FillRectangle(Brush("#008c45"), new Rect(0, 0, w / 3, h));
                    context.FillRectangle(Brush("#cd212a"), new Rect(w * 2 / 3, 0, w / 3, h));
                    break;
                case "pt":
                    DrawPortugal(context, w, h);
                    break;
                case "hi":
                    DrawIndia(context, w, h);
                    break;
                case "zh":
                    DrawChina(context, w, h);
                    break;
                case "ar":
                    // There is no flag of the language. The Emirates match the number and date formats used.
                    context.FillRectangle(White, area);
                    context.FillRectangle(Brush("#00732f"), new Rect(0, 0, w, h / 3));
                    context.FillRectangle(Brushes.Black, new Rect(0, h * 2 / 3, w, h / 3));
                    context.FillRectangle(Brush("#ff0000"), new Rect(0, 0, w / 4, h));
                    break;
                case "ja":
                    context.FillRectangle(White, area);
                    context.DrawEllipse(Brush("#bc002d"), null, area.Center, h * 0.3, h * 0.3);
                    break;
                case "en":
                    DrawUnionJack(context, w, h);
                    break;
            }
        }

        context.DrawRectangle(null, Border, new RoundedRect(area.Deflate(0.5), 2));
    }

    private static void DrawUnionJack(DrawingContext context, double w, double h)
    {
        var red = Brush("#c8102e");
        context.FillRectangle(Brush("#012169"), new Rect(0, 0, w, h));
        var center = new Point(w / 2, h / 2);
        Point[] corners = [new(0, 0), new(w, 0), new(w, h), new(0, h)];
        var diagonal = new Pen(White, h / 5);
        context.DrawLine(diagonal, corners[0], corners[2]);
        context.DrawLine(diagonal, corners[1], corners[3]);

        // The red diagonals are not centred: each one lies on the clockwise side of its white arm.
        foreach (var corner in corners)
        {
            var direction = (corner - center) / Point.Distance(corner, center);
            var offset = new Vector(-direction.Y, direction.X) * (h / 30);
            context.DrawLine(new Pen(red, h / 15), center - offset, corner - offset + (direction * h));
        }

        context.FillRectangle(White, new Rect(0, h / 3, w, h / 3));
        context.FillRectangle(White, new Rect((w / 2) - (h / 6), 0, h / 3, h));
        context.FillRectangle(red, new Rect(0, h * 2 / 5, w, h / 5));
        context.FillRectangle(red, new Rect((w / 2) - (h / 10), 0, h / 5, h));
    }

    /// <summary>The coat of arms is reduced to what is recognizable at this size.</summary>
    private static void DrawPortugal(DrawingContext context, double w, double h)
    {
        var center = new Point(w * 2 / 5, h / 2);
        context.FillRectangle(Brush("#ff0000"), new Rect(0, 0, w, h));
        context.FillRectangle(Brush("#006600"), new Rect(0, 0, w * 2 / 5, h));
        context.DrawEllipse(Brush("#ffcc00"), null, center, h / 4, h / 4);
        context.DrawEllipse(Brush("#ff0000"), null, center, h / 6, h / 6);
        context.DrawEllipse(White, null, center, h / 10, h / 10);
    }

    private static void DrawIndia(DrawingContext context, double w, double h)
    {
        var center = new Point(w / 2, h / 2);
        var radius = h * 0.13;
        var blue = Brush("#000080");
        context.FillRectangle(White, new Rect(0, 0, w, h));
        context.FillRectangle(Brush("#ff9933"), new Rect(0, 0, w, h / 3));
        context.FillRectangle(Brush("#138808"), new Rect(0, h * 2 / 3, w, h / 3));
        context.DrawEllipse(null, new Pen(blue, h / 24), center, radius, radius);
        for (var i = 0; i < 24; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.PI / 12);
            context.DrawLine(new Pen(blue, h / 120), center, center + new Vector(cos * radius, sin * radius));
        }
    }

    private static void DrawChina(DrawingContext context, double w, double h)
    {
        context.FillRectangle(Brush("#ee1c25"), new Rect(0, 0, w, h));
        var unit = h / 20;
        var big = new Point(5 * unit, 5 * unit);
        DrawStar(context, big, 3 * unit, -Math.PI / 2);
        foreach (var small in new[] { new Point(10, 2), new Point(12, 4), new Point(12, 7), new Point(10, 9) })
        {
            // One point of every small star faces the big one.
            var center = small * unit;
            DrawStar(context, center, unit, Math.Atan2(big.Y - center.Y, big.X - center.X));
        }
    }

    private static void DrawStar(DrawingContext context, Point center, double radius, double angle)
    {
        var points = Enumerable.Range(0, 10).Select(i =>
        {
            var (sin, cos) = Math.SinCos(angle + (i * Math.PI / 5));
            return center + (new Vector(cos, sin) * (i % 2 == 0 ? radius : radius * 0.382));
        });
        context.DrawGeometry(Brush("#ffff00"), null, new PolylineGeometry(points, true));
    }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));
}
