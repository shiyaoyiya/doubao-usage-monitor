using System;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Pen = System.Windows.Media.Pen;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DoubaoUsageMonitor;

/// <summary>Small circular progress ring used inside the pill.</summary>
public sealed class RingControl : FrameworkElement
{
    public double Percent { get; set; }
    public Color Fg { get; set; }
    public Color Bg { get; set; }

    public void Set(double percent, Color fg, Color bg)
    {
        Percent = percent; Fg = fg; Bg = bg;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double thick = 1.8;
        double r = Math.Min(w, h) / 2.0 - thick / 2.0;
        var center = new Point(w / 2.0, h / 2.0);
        var trackPen = new Pen(new SolidColorBrush(Bg), thick);
        trackPen.Freeze();
        dc.DrawEllipse(null, trackPen, center, r, r);

        double pct = Math.Max(0, Math.Min(100, Percent));
        if (pct <= 0.05) return;
        double sweep = pct / 100.0 * 360.0;
        double angle = -90.0;
        Point start = PointOnCircle(center, r, angle);
        Point end = PointOnCircle(center, r, angle + sweep);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(start, false, false);
            if (sweep >= 359.9)
            {
                Point mid = PointOnCircle(center, r, angle + 180);
                ctx.ArcTo(mid, new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.ArcTo(start, new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            else
            {
                ctx.ArcTo(end, new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
        }
        geo.Freeze();
        var pen = new Pen(new SolidColorBrush(Fg), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    private static Point PointOnCircle(Point c, double r, double deg)
    {
        double rad = deg * Math.PI / 180.0;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }
}