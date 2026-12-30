using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Image = System.Windows.Controls.Image;
using FontFamily = System.Windows.Media.FontFamily;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace DoubaoUsageMonitor;

public sealed class ToastWindow : Window
{
    private static ToastWindow? _current;
    private static ImageSource? _gaugeIcon;
    private readonly DispatcherTimer _timer;

    public static void ShowNotification(string message, bool ok = true)
    {
        try
        {
            _current?.Close();
            var toast = new ToastWindow(message, ok);
            _current = toast;
            toast.Closed += (_, _) => { if (ReferenceEquals(_current, toast)) _current = null; };
            toast.Show();
        }
        catch { }
    }

    private static bool IsDarkTheme()
    {
        try
        {
            var v = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0);
            return Convert.ToInt32(v) == 0;
        }
        catch { return true; }
    }

    private static ImageSource? LoadGaugeIcon()
    {
        if (_gaugeIcon != null) return _gaugeIcon;
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return null;
            using var ico = Drawing.Icon.ExtractAssociatedIcon(exe);
            if (ico == null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(
                ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(64, 64));
            src.Freeze();
            _gaugeIcon = src;
            return src;
        }
        catch { return null; }
    }

    private ToastWindow(string message, bool ok)
    {
        var pal = UiPalette.For(IsDarkTheme());

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Focusable = false;
        IsTabStop = false;

        var iconImage = new Image
        {
            Width = 22,
            Height = 22,
            Stretch = Stretch.Uniform,
            Source = LoadGaugeIcon(),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        var iconBadge = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = new SolidColorBrush(Color.FromRgb(0x24, 0x25, 0x28)),
            Child = iconImage,
            VerticalAlignment = System.Windows.VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 12, 0),
            IsHitTestVisible = false
        };

        var titleBlock = new TextBlock
        {
            Text = "豆包用量",
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = pal.Brush(pal.Text),
            IsHitTestVisible = false
        };
        var msgBlock = new TextBlock
        {
            Text = message,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 12.5,
            Foreground = pal.Brush(pal.TextMuted),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 286,
            Margin = new Thickness(0, 3, 0, 0),
            IsHitTestVisible = false
        };
        var textStack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        textStack.Children.Add(titleBlock);
        textStack.Children.Add(msgBlock);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        row.Children.Add(iconBadge);
        row.Children.Add(textStack);

        var root = new Border
        {
            Background = pal.Brush(pal.PanelBg),
            BorderBrush = pal.Brush(pal.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 12, 16, 12),
            Child = row,
            Cursor = System.Windows.Input.Cursors.Hand,
            Effect = new DropShadowEffect
            {
                BlurRadius = 20,
                ShadowDepth = 4,
                Opacity = 0.32,
                Color = Colors.Black
            }
        };
        root.MouseLeftButtonUp += (_, _) => FadeOutAndClose();
        Content = root;

        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 16;
            Top = wa.Bottom - ActualHeight - 16;

            Opacity = 0;
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, anim);
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3600) };
        _timer.Tick += (_, _) => FadeOutAndClose();
        _timer.Start();
    }

    private bool _closing;
    private void FadeOutAndClose()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        var anim = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(180));
        anim.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, anim);
    }

    protected override void OnClosed(EventArgs e)
    {
        try { _timer.Stop(); } catch { }
        base.OnClosed(e);
    }
}