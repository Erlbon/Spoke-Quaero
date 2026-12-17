using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Quaero;

/// <summary>
/// Roda's box (design.md, 2722): a Border whose corners are cut at 45° instead of rounded. Every corner of CornerRadius is
/// read as the length of the cut (about 4 px on a button, 6 px on a panel). Roda draws this with its own DecoBorder; Quaero
/// also runs without Roda, so it carries this smaller copy.
/// </summary>
public sealed class CutBorder : Border
{
    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        var line = BorderThickness.Left;
        var cut = Math.Min(CornerRadius.TopLeft, Math.Min(size.Width, size.Height) / 2);
        var outer = Octagon(0, 0, size.Width, size.Height, cut);
        var inner = line > 0 && BorderBrush != null
            ? Octagon(line, line, size.Width - 2 * line, size.Height - 2 * line, Math.Max(0, cut - 0.586 * line))
            : outer;
        if (Background != null) dc.DrawGeometry(Background, null, inner);
        if (inner != outer) dc.DrawGeometry(BorderBrush, null, new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner));
    }

    private static Geometry Octagon(double x, double y, double w, double h, double c)
    {
        var figure = new PathFigure { StartPoint = new Point(x + c, y), IsClosed = true };
        foreach (var point in new[]
                 {
                     new Point(x + w - c, y), new Point(x + w, y + c), new Point(x + w, y + h - c), new Point(x + w - c, y + h),
                     new Point(x + c, y + h), new Point(x, y + h - c), new Point(x, y + c),
                 })
            figure.Segments.Add(new LineSegment(point, true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }
}
