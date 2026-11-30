using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FrameCore.Core;

namespace FrameCore.UI.Infrastructure;

/// <summary>One value of the overlay: label, text and an optional colour (temperatures, alerts).</summary>
public sealed record OverlayCell(string Key, string Label, string Value, Brush? Color, Brush Dot);

/// <summary>
/// The performance overlay (2.3): a small translucent panel that stays above every window (desktop, browser, games in
/// borderless or windowed mode), never takes the focus and lets every click go through to what is underneath.
/// Built in code (no XAML) and updated in place once a second: no allocation of new elements while it runs.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Border _panel;
    private readonly StackPanel _root = new();
    private readonly Border _alert;
    private readonly TextBlock _alertText;
    private Panel _rows = new StackPanel();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly Dictionary<string, (TextBlock label, TextBlock value, Ellipse dot)> _cells = new();
    private readonly DispatcherTimer _keepOnTop;
    private string _position = "TopLeft";
    private string _layoutSignature = "";
    private static readonly Brush LabelBrush = Frozen(Color.FromRgb(0xC9, 0xC1, 0xB6));
    private static readonly Brush ValueBrush = Brushes.White;

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        IsHitTestVisible = false;
        Title = "FrameCore overlay";
        if (Application.Current?.TryFindResource("Font.Ui") is FontFamily f) FontFamily = f;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        _alertText = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12, TextWrapping = TextWrapping.NoWrap };
        _alert = new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 0, 6),
            Background = Frozen(Color.FromRgb(0xDC, 0x26, 0x26)), Child = _alertText, Visibility = Visibility.Collapsed,
        };
        _root.Children.Add(_alert);
        _root.Children.Add(_rows);
        _panel = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(11, 8, 13, 8), Child = _root, LayoutTransform = _scale,
            BorderThickness = new Thickness(1), BorderBrush = Frozen(Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF)),
            Background = new SolidColorBrush(Color.FromArgb(190, 0x14, 0x12, 0x10)),
        };
        Content = _panel;
        SizeChanged += (_, _) => Reposition();
        _keepOnTop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _keepOnTop.Tick += (_, _) => KeepOnTop();
        _keepOnTop.Start();
        Closed += (_, _) => _keepOnTop.Stop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        // Click-through, never activated, not in Alt+Tab.
        var ex = GetWindowLong(h, GwlExStyle);
        SetWindowLong(h, GwlExStyle, ex | WsExTransparent | WsExLayered | WsExToolWindow | WsExNoActivate);
    }

    /// <summary>Applies size, opacity and position; rebuilds the rows when the list of values or the layout changes.</summary>
    public void Configure(OverlaySettings s, IReadOnlyList<(string key, string label)> items)
    {
        _scale.ScaleX = _scale.ScaleY = Math.Clamp(s.Scale, 0.7, 1.8);
        if (_panel.Background is SolidColorBrush bg && !bg.IsFrozen)
            bg.Color = Color.FromArgb((byte)Math.Round(Math.Clamp(s.Opacity, 0.15, 1) * 255), 0x14, 0x12, 0x10);
        _position = s.Position;
        var signature = s.Layout + "|" + s.ShowLabels + "|" + string.Join(",", items.Select(i => i.key + "=" + i.label));
        if (signature != _layoutSignature)
        {
            _layoutSignature = signature;
            Build(s, items);
        }
        Reposition();
    }

    private void Build(OverlaySettings s, IReadOnlyList<(string key, string label)> items)
    {
        _root.Children.Remove(_rows);
        _cells.Clear();
        var horizontal = s.Layout == "horizontal";
        _rows = horizontal ? new WrapPanel { MaxWidth = 1400 } : new StackPanel();
        foreach (var (key, label) in items)
        {
            var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var l = new TextBlock { Text = label, Foreground = LabelBrush, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var v = new TextBlock { Text = "—", Foreground = ValueBrush, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
            if (!s.ShowLabels) l.Visibility = Visibility.Collapsed;
            FrameworkElement row;
            if (horizontal)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 16, 1) };
                sp.Children.Add(dot); sp.Children.Add(l); sp.Children.Add(v);
                row = sp;
            }
            else
            {
                var g = new Grid { Margin = new Thickness(0, 1, 0, 1), MinWidth = s.ShowLabels ? 190 : 0 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(l, 1); Grid.SetColumn(v, 2);
                g.Children.Add(dot); g.Children.Add(l); g.Children.Add(v);
                row = g;
            }
            _rows.Children.Add(row);
            _cells[key] = (l, v, dot);
        }
        _root.Children.Add(_rows);
    }

    /// <summary>New values (once a second). Unknown keys are ignored.</summary>
    public void Update(IEnumerable<OverlayCell> cells, string? alert)
    {
        foreach (var c in cells)
        {
            if (!_cells.TryGetValue(c.Key, out var cell)) continue;
            cell.value.Text = c.Value;
            cell.value.Foreground = c.Color ?? ValueBrush;
            cell.dot.Fill = c.Dot;
        }
        _alertText.Text = alert ?? "";
        _alert.Visibility = string.IsNullOrEmpty(alert) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Reposition()
    {
        // Full screen bounds (games cover the task bar), 14 px from the edges, primary screen.
        double w = ActualWidth, h = ActualHeight;
        double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
        const double m = 14;
        var left = _position switch { "TopRight" or "BottomRight" => sw - w - m, "TopCenter" => (sw - w) / 2, _ => m };
        var top = _position is "BottomLeft" or "BottomRight" ? sh - h - m - 40 : m;
        Left = Math.Max(0, left);
        Top = Math.Max(0, top);
    }

    private void KeepOnTop()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>PNG of the panel (automated tour and documentation).</summary>
    public void SaveImage(string path)
    {
        _panel.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(_panel);
        var w = (int)Math.Ceiling(_panel.ActualWidth * _scale.ScaleX * dpi.DpiScaleX) + 2;
        var h = (int)Math.Ceiling(_panel.ActualHeight * _scale.ScaleY * dpi.DpiScaleY) + 2;
        if (w < 4 || h < 4) return;
        var rtb = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        // Rendered on a game-like dark background so the translucency reads as it does on screen.
        var host = new DrawingVisual();
        using (var dc = host.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x4A, 0x6B), Color.FromRgb(0x6B, 0x8F, 0x5A), 45), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(_panel), null, new Rect(0, 0, w / dpi.DpiScaleX, h / dpi.DpiScaleY));
        }
        rtb.Render(host);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20, WsExLayered = 0x80000, WsExToolWindow = 0x80, WsExNoActivate = 0x8000000;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
