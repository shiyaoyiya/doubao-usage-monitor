using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using FontFamily = System.Windows.Media.FontFamily;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;

namespace DoubaoUsageMonitor;

public sealed class DetailWindow : Window
{
    private readonly Border _root;
    private string _lastKey = "";
    private UiPalette _palette = UiPalette.For(true);

    public event Action? RefreshClicked;
    public event Action? CloseClicked;

    public DetailWindow()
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
        Width = 348;
        SizeToContent = SizeToContent.Height;

        _root = new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 15, 18, 13)
        };
        Content = _root;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            Native.MakeOverlayWindow(hwnd);
        };
    }

    private static TextBlock Txt(string s, double size, Color color, FontWeight? weight = null)
    {
        return new TextBlock
        {
            Text = s,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = size,
            Foreground = new SolidColorBrush(color),
            FontWeight = weight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
    }

    private Border MakeLink(string text, Color fg, Action onClick, bool enabled = true)
    {
        var tb = Txt(text, 12.5, enabled ? fg : _palette.TextDim, FontWeights.Medium);
        var bd = new Border
        {
            Background = System.Windows.Media.Brushes.Transparent,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 4, 7, 4),
            Child = tb,
            Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
            IsHitTestVisible = enabled
        };
        if (enabled)
        {
            bd.MouseEnter += (_, _) => bd.Background = new SolidColorBrush(_palette.HoverFill);
            bd.MouseLeave += (_, _) => bd.Background = System.Windows.Media.Brushes.Transparent;
            bd.MouseLeftButtonUp += (_, e) => { onClick(); e.Handled = true; };
        }
        return bd;
    }

    private UIElement MakeHeaderRow(string left, string right, Color leftColor, Color rightColor, double fontSize = 13.0)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = Txt(left, fontSize, leftColor, FontWeights.Normal);
        var r = Txt(right, fontSize, rightColor, FontWeights.Normal);
        r.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
        Grid.SetColumn(l, 0);
        Grid.SetColumn(r, 1);
        g.Children.Add(l);
        g.Children.Add(r);
        return g;
    }

    private UIElement MakeBreakdownRow(string label, double pct, Color dotColor)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var dot = new Ellipse
        {
            Width = 7, Height = 7,
            Fill = new SolidColorBrush(dotColor),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 11, 0)
        };
        var l = Txt(label, 13.5, _palette.Text);
        l.Margin = new Thickness(0, 1, 0, 0);
        var r = Txt(pct.ToString("0.0", CultureInfo.InvariantCulture) + "%", 13.5, _palette.TextMuted);
        r.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
        Grid.SetColumn(dot, 0);
        Grid.SetColumn(l, 1);
        Grid.SetColumn(r, 2);
        g.Children.Add(dot);
        g.Children.Add(l);
        g.Children.Add(r);
        return g;
    }

    public bool SetState(UsageData? data, bool stale, bool dark, string? errorNote, bool refreshing)
    {
        _palette = UiPalette.For(dark);
        bool hasData = data != null;
        if (hasData && double.IsNaN(data!.Percent)) hasData = false;

        string key = $"{dark}|{stale}|{refreshing}|{errorNote}|{(hasData ? data!.UpdatedAt.Ticks : 0)}|{(hasData ? $"{data!.Used}/{data.Total}/{data.Percent:0.0}/{data.MsgPct:0.0}/{data.SysPct:0.0}/{data.ToolPct:0.0}/{data.SkillPct:0.0}/{data.Quota}/{data.GiftText}" : "")}";
        _root.Background = new SolidColorBrush(_palette.PanelBg);
        _root.BorderBrush = new SolidColorBrush(_palette.PanelBorder);
        if (key == _lastKey) return false;
        _lastKey = key;

        var stack = new StackPanel();

        // header
        var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Txt("用量", 16, _palette.Text, FontWeights.SemiBold);
        var close = MakeLink("✕", _palette.TextDim, () => CloseClicked?.Invoke());
        close.Padding = new Thickness(6, 2, 6, 2);
        Grid.SetColumn(title, 0);
        Grid.SetColumn(close, 1);
        header.Children.Add(title);
        header.Children.Add(close);
        stack.Children.Add(header);

        // context summary
        string ctxRight = hasData
            ? $"{data!.Used}/{data.Total} · {data.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%"
            : "—";
        stack.Children.Add(MakeHeaderRow("上下文用量", ctxRight, _palette.Text, stale ? _palette.TextDim : _palette.TextMuted, 13.5));

        // context bar
        var bar = new SegmentBar { Margin = new Thickness(0, 8, 0, 14), Height = 5 };
        if (hasData)
        {
            bar.Set(new List<(double, Color)>
            {
                (data!.MsgPct, _palette.Seg1),
                (data.SysPct, _palette.Seg2),
                (data.ToolPct, _palette.Seg3),
                (data.SkillPct, _palette.Seg4),
            }, _palette.Track, 5);
        }
        else
        {
            bar.Set(new List<(double, Color)>(), _palette.Track, 5);
        }
        stack.Children.Add(bar);

        // breakdown rows
        stack.Children.Add(MakeBreakdownRow("对话消息", hasData ? data!.MsgPct : 0, _palette.Seg1));
        stack.Children.Add(MakeBreakdownRow("系统提示词", hasData ? data!.SysPct : 0, _palette.Seg2));
        stack.Children.Add(MakeBreakdownRow("工具及子智能体", hasData ? data!.ToolPct : 0, _palette.Seg3));
        var lastRow = MakeBreakdownRow("技能", hasData ? data!.SkillPct : 0, _palette.Seg4);
        if (lastRow is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 0, 2);
        stack.Children.Add(lastRow);

        // separator
        stack.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(_palette.PanelBorder),
            Margin = new Thickness(0, 11, 0, 11)
        });

        // quota
        string quota = hasData && !string.IsNullOrEmpty(data!.Quota) ? data.Quota + "  ↗" : "—";
        stack.Children.Add(MakeHeaderRow("可用额度", quota, _palette.TextMuted, _palette.TextMuted, 13.0));
        var gap = new Border { Height = 8 };
        stack.Children.Add(gap);

        // gift
        string gift = hasData && !string.IsNullOrEmpty(data!.GiftText) ? data.GiftText : "—";
        stack.Children.Add(MakeHeaderRow("赠送", gift, _palette.Text, _palette.TextMuted, 13.0));
        if (hasData && data!.GiftUsed.HasValue && data.GiftTotal.HasValue && data.GiftTotal.Value > 0)
        {
            var giftBar = new SegmentBar { Margin = new Thickness(0, 8, 0, 0), Height = 5 };
            double gp = data.GiftUsed.Value / data.GiftTotal.Value * 100.0;
            giftBar.Set(new List<(double, Color)> { (gp, _palette.Accent) }, _palette.Track, 5);
            stack.Children.Add(giftBar);
        }

        // footer
        string updated = hasData
            ? (stale ? $"上次更新于 {data!.UpdatedAt:HH:mm}" : $"更新于 {data!.UpdatedAt:HH:mm}")
            : "尚未读取";
        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var upd = Txt(updated, 11.5, string.IsNullOrEmpty(errorNote) ? _palette.TextDim : _palette.Warn);
        string refreshLabel = refreshing ? (hasData ? "刷新中…" : "读取中…") : (hasData ? "立即刷新" : "读取用量");
        var refresh = MakeLink(refreshLabel, _palette.Accent, () => RefreshClicked?.Invoke(), !refreshing);
        refresh.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(upd, 0);
        Grid.SetColumn(refresh, 1);
        footer.Children.Add(upd);
        footer.Children.Add(refresh);
        stack.Children.Add(footer);

        if (!string.IsNullOrEmpty(errorNote))
        {
            var note = Txt(errorNote, 11.5, _palette.Warn);
            note.Margin = new Thickness(0, 6, 0, 0);
            note.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(note);
        }

        _root.Child = stack;
        return true;
    }

    public void MeasurePanel()
    {
        UpdateLayout();
    }
}
