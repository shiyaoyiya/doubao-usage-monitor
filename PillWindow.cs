using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using FontFamily = System.Windows.Media.FontFamily;
using Brushes = System.Windows.Media.Brushes;
using Orientation = System.Windows.Controls.Orientation;
using Cursors = System.Windows.Input.Cursors;
using Size = System.Windows.Size;

namespace DoubaoUsageMonitor;

public sealed class PillWindow : Window
{
    private readonly Border _root;
    private readonly StackPanel _stack;
    private readonly RingControl _ring;
    private readonly TextBlock _text;
    private UiPalette _palette = UiPalette.For(true);
    private bool _hover;
    private string _lastKey = "";

    public event Action? Clicked;
    public string CurrentText { get; private set; } = "";
    public bool IsCompact { get; private set; }
    public bool IsStale { get; private set; }
    public double? Percent { get; private set; }

    public PillWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Focusable = false;
        IsTabStop = false;

        _ring = new RingControl
        {
            Width = 13, Height = 13,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _text = new TextBlock
        {
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            IsHitTestVisible = false
        };
        _stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        _stack.Children.Add(_ring);
        _stack.Children.Add(_text);

        _root = new Border
        {
            Height = 32,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 0, 10, 0),
            Child = _stack,
            Cursor = Cursors.Hand,
            Background = System.Windows.Media.Brushes.Transparent
        };
        Content = _root;

        _root.MouseEnter += (_, _) => { _hover = true; ApplyColors(); };
        _root.MouseLeave += (_, _) => { _hover = false; ApplyColors(); };
        _root.MouseLeftButtonUp += (_, e) => { Clicked?.Invoke(); e.Handled = true; };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            Native.MakeOverlayWindow(hwnd);
        };
    }

    private static string ShortTotal(string total)
    {
        // 300.0K -> 300K, 1.0M -> 1M
        if (total.EndsWith(".0K", StringComparison.OrdinalIgnoreCase)) return total[..^3] + "K";
        if (total.EndsWith(".0M", StringComparison.OrdinalIgnoreCase)) return total[..^3] + "M";
        if (total.EndsWith(".0", StringComparison.Ordinal)) return total[..^2];
        return total;
    }

    public const int LevelFull = 0;
    public const int LevelCompact = 1;
    public const int LevelTiny = 2;

    private static double FontSizeFor(int level) => level == LevelFull ? 12.5 : 11.5;
    private static double PadFor(int level) => level == LevelFull ? 10 : (level == LevelCompact ? 8 : 7);
    private static double RingSizeFor(int level) => level == LevelFull ? 13 : 12;
    private static double RingMarginFor(int level) => level == LevelFull ? 6 : (level == LevelCompact ? 5 : 4);

    public static string BuildText(UsageData? data, bool stale, int level)
    {
        if (data == null) return "上下文 —";
        string pct = data.Percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        if (level == LevelTiny) return pct;
        string used = data.Used;
        string total = level == LevelFull ? data.Total : ShortTotal(data.Total);
        return level == LevelFull ? $"上下文 {pct} · {used}/{total}" : $"{pct} · {used}/{total}";
    }

    /// <summary>Natural pill width in DIPs for a given text (used to pick full/compact/tiny).</summary>
    public double MeasureTextWidth(string text, int level, bool hasData)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = FontSizeFor(level),
            FontWeight = FontWeights.Medium
        };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = tb.DesiredSize.Width;
        if (hasData) w += RingSizeFor(level) + RingMarginFor(level); // ring + margin
        w += PadFor(level) * 2 + 2; // padding + border
        return Math.Ceiling(w);
    }

    /// <summary>Update the pill visuals; returns the natural width in DIPs.</summary>
    public double SetState(UsageData? data, bool stale, bool dark, int level, string? tip = null)
    {
        if (data == null || double.IsNaN(data.Percent)) { stale = false; }
        string text = BuildText(data, stale, level);
        string key = $"{text}|{stale}|{dark}|{level}|{(data?.Percent ?? -1):0.0}|{(data?.UpdatedAt.Ticks ?? 0)}";
        _palette = UiPalette.For(dark);
        IsCompact = level > LevelFull;
        IsStale = stale;
        Percent = data?.Percent;
        CurrentText = text;
        ToolTip = tip;
        if (key != _lastKey)
        {
            _lastKey = key;
            _text.Text = text;
            _text.FontSize = FontSizeFor(level);
            double ringSize = RingSizeFor(level);
            _ring.Width = _ring.Height = ringSize;
            _ring.Margin = new Thickness(0, 0, RingMarginFor(level), 0);
            double pad = PadFor(level);
            _root.Padding = new Thickness(pad, 0, pad, 0);
            Color fg;
            if (data == null || stale) fg = _palette.TextMuted;
            else if (data.Percent >= 85) fg = _palette.Danger;
            else if (data.Percent >= 70) fg = _palette.Warn;
            else fg = _palette.Text;
            _text.Foreground = new SolidColorBrush(fg);
            _ring.Visibility = (data == null) ? Visibility.Collapsed : Visibility.Visible;
            if (data != null)
            {
                Color ringFg = stale ? _palette.TextDim : (data.Percent >= 85 ? _palette.Danger : data.Percent >= 70 ? _palette.Warn : _palette.Accent);
                _ring.Set(data.Percent, ringFg, _palette.Track);
            }
            ApplyColors();
        }
        _root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(_root.DesiredSize.Width);
    }

    private void ApplyColors()
    {
        if (_palette == null) return;
        _root.Background = new SolidColorBrush(_hover ? _palette.PillBgHover : _palette.PillBg);
        _root.BorderBrush = new SolidColorBrush(_palette.PillBorder);
    }
}

