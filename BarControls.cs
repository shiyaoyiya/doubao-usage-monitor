using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DoubaoUsageMonitor;

/// <summary>Horizontal rounded bar made of colored segments, each expressed as % of the full track.</summary>
public sealed class SegmentBar : FrameworkElement
{
    public List<(double Pct, Color Color)> Segments { get; } = new();
    public Color TrackColor { get; set; }
    public double BarHeight { get; set; } = 5;

    public void Set(List<(double Pct, Color Color)> segments, Color track, double height = 5)
    {
        Segments.Clear();
        Segments.AddRange(segments);
        TrackColor = track;
        BarHeight = height;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return new Size(0, BarHeight);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = BarHeight;
        if (w <= 0 || h <= 0) return;
        double r = h / 2.0;
        var trackBrush = new SolidColorBrush(TrackColor);
        trackBrush.Freeze();
        dc.DrawRoundedRectangle(trackBrush, null, new Rect(0, 0, w, h), r, r);

        double cum = 0;
        foreach (var (pct, color) in Segments)
        {
            double p = Math.Max(0, Math.Min(100, pct));
            if (p <= 0.001) { cum += p; continue; }
            double x0 = cum / 100.0 * w;
            double x1 = Math.Min(w, (cum + p) / 100.0 * w);
            double segW = x1 - x0;
            if (segW > 0.6)
            {
                double sr = Math.Min(r, segW / 2.0);
                var b = new SolidColorBrush(color);
                b.Freeze();
                dc.DrawRoundedRectangle(b, null, new Rect(x0, 0, segW, h), sr, sr);
            }
            cum += p;
        }
    }
}