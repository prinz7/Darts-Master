using Avalonia;
using Avalonia.Controls;

namespace DartsMaster.UI.Controls;

/// <summary>Shows two children side by side in the ratio 3:2, or below each other if there is little space.</summary>
public sealed class SplitPanel : Panel
{
    private const double Gap = 16;
    private const double MinWidthForTwo = 560;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (first, second) = Widths(availableSize.Width);
        Children[0].Measure(new Size(first, double.PositiveInfinity));
        Children[1].Measure(new Size(second, double.PositiveInfinity));
        var (a, b) = (Children[0].DesiredSize, Children[1].DesiredSize);
        return IsSplit(availableSize.Width)
            ? new Size(a.Width + Gap + b.Width, Math.Max(a.Height, b.Height))
            : new Size(Math.Max(a.Width, b.Width), a.Height + Gap + b.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (first, second) = Widths(finalSize.Width);
        var top = Children[0].DesiredSize.Height;
        var isSplit = IsSplit(finalSize.Width);
        Children[0].Arrange(new Rect(0, 0, first, isSplit ? finalSize.Height : top));
        Children[1].Arrange(isSplit
            ? new Rect(first + Gap, 0, second, finalSize.Height)
            : new Rect(0, top + Gap, second, Children[1].DesiredSize.Height));
        return finalSize;
    }

    private static bool IsSplit(double width) => width >= MinWidthForTwo;

    private static (double First, double Second) Widths(double width) =>
        IsSplit(width) ? ((width - Gap) * 0.6, (width - Gap) * 0.4) : (width, width);
}
