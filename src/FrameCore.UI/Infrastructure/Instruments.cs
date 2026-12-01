using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FrameCore.UI.Infrastructure;

/// <summary>A labelled line on a meter's scale ("Base 3.6 GHz", "Max 4.7 GHz").</summary>
public sealed record MeterMark(double Value, string Label);

/// <summary>
/// Segmented level meter, like an audio VU meter: lit segments rise with the value (smoothly), a thin peak marker
/// lingers on the highest recent value, and every segment takes the colour of its height on the scale (calm → hot).
/// Vertical (clock, power) or horizontal (video memory, power in a row).
/// </summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(LevelMeter),
        new PropertyMetadata(double.NaN, (d, e) => ((LevelMeter)d).OnValue((double)e.NewValue)));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(nameof(Segments), typeof(int), typeof(LevelMeter),
        new FrameworkPropertyMetadata(20, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HorizontalProperty = DependencyProperty.Register(nameof(Horizontal), typeof(bool), typeof(LevelMeter),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>"heat" (green → yellow → red), "cool" (blue → violet) or "brand" (orange → pink).</summary>
    public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register(nameof(Palette), typeof(string), typeof(LevelMeter),
        new FrameworkPropertyMetadata("heat", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MarksProperty = DependencyProperty.Register(nameof(Marks), typeof(IReadOnlyList<MeterMark>), typeof(LevelMeter),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public int Segments { get => (int)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public bool Horizontal { get => (bool)GetValue(HorizontalProperty); set => SetValue(HorizontalProperty, value); }
    public string Palette { get => (string)GetValue(PaletteProperty); set => SetValue(PaletteProperty, value); }
    public IReadOnlyList<MeterMark>? Marks { get => (IReadOnlyList<MeterMark>?)GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    private double _peak = double.NaN;
    private DateTime _peakAt;

    private void OnValue(double v)
    {
        var target = double.IsNaN(v) ? 0 : Fraction(v);
        if (!double.IsNaN(v) && (double.IsNaN(_peak) || v >= _peak || DateTime.UtcNow - _peakAt > TimeSpan.FromSeconds(2.5)))
        {
            _peak = v; _peakAt = DateTime.UtcNow;
        }
        if (!Motion.Enabled) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, target); return; }
        BeginAnimation(ShownProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(500)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private double Fraction(double v) => Math.Clamp((v - Minimum) / Math.Max(1e-9, Maximum - Minimum), 0, 1);

    /// <summary>Fills from zero again (page shown).</summary>
    public void Replay(TimeSpan delay)
    {
        if (!Motion.Enabled || double.IsNaN(Value)) return;
        BeginAnimation(ShownProperty, new DoubleAnimation(0, Fraction(Value), TimeSpan.FromMilliseconds(800)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public static Color ColorOf(string palette, double f)
    {
        (double, string)[] stops = palette switch
        {
            "cool" => [(0, "#38BDF8"), (0.5, "#2F7BF6"), (1, "#8B5CF6")],
            "brand" => [(0, "#FFB15C"), (0.5, "#FF6B2C"), (1, "#E0336C")],
            "violet" => [(0, "#C9A6FF"), (0.6, "#8B5CF6"), (1, "#6D28D9")],
            _ => [(0, "#22C55E"), (0.55, "#A3D63A"), (0.72, "#FFB400"), (0.86, "#FF6B2C"), (1, "#EF4444")],
        };
        for (var i = 1; i < stops.Length; i++)
        {
            if (f > stops[i].Item1) continue;
            var c0 = (Color)ColorConverter.ConvertFromString(stops[i - 1].Item2); var c1 = (Color)ColorConverter.ConvertFromString(stops[i].Item2);
            var k = (f - stops[i - 1].Item1) / Math.Max(1e-9, stops[i].Item1 - stops[i - 1].Item1);
            return Color.FromRgb((byte)(c0.R + (c1.R - c0.R) * k), (byte)(c0.G + (c1.G - c0.G) * k), (byte)(c0.B + (c1.B - c0.B) * k));
        }
        return (Color)ColorConverter.ConvertFromString(stops[^1].Item2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;
        var n = Math.Max(4, Segments);
        var shown = (double)GetValue(ShownProperty);
        var track = TryFindResource("Brush.Inset") as Brush ?? Brushes.LightGray;
        var muted = TryFindResource("Brush.TextMuted") as Brush ?? Brushes.Gray;
        var text = TryFindResource("Brush.Text") as Brush ?? Brushes.Black;
        var font = TryFindResource("Font.Ui") as FontFamily ?? new FontFamily("Segoe UI");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var marks = Marks ?? [];
        // Room for the scale labels on the right (vertical) or below (horizontal).
        var labelRoom = marks.Count > 0 ? (Horizontal ? 16 : 58) : 0;
        var len = Horizontal ? w : h;
        var thick = Horizontal ? h - labelRoom : w - labelRoom;
        var gap = Math.Max(2, len / n * 0.22);
        var seg = (len - gap * (n - 1)) / n;
        for (var i = 0; i < n; i++)
        {
            var f0 = (double)i / n;
            var lit = shown > f0 + 0.5 / n || (i == 0 && shown > 0.01);
            var c = ColorOf(Palette, (i + 0.5) / n);
            Brush b = lit ? new SolidColorBrush(c) : track;
            var r = Horizontal ? new Rect(i * (seg + gap), 0, seg, thick) : new Rect(0, h - (i + 1) * seg - i * gap, thick, seg);
            dc.DrawRoundedRectangle(b, null, r, 2.5, 2.5);
            if (lit && i == (int)Math.Floor(shown * n - 0.5) && Motion.Enabled)
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)), null, Inflate(r, 3), 4, 4);
        }
        // Peak marker: the highest recent value, a thin line that lingers.
        if (!double.IsNaN(_peak))
        {
            var pf = Fraction(_peak);
            var pc = new SolidColorBrush(ColorOf(Palette, pf));
            if (Horizontal) dc.DrawRoundedRectangle(pc, null, new Rect(Math.Clamp(pf * len - 1.5, 0, len - 3), -3, 3, thick + 6), 1.5, 1.5);
            else dc.DrawRoundedRectangle(pc, null, new Rect(-3, Math.Clamp(h - pf * len - 1.5, 0, h - 3), thick + 6, 3), 1.5, 1.5);
        }
        foreach (var m in marks)
        {
            var f = Fraction(m.Value);
            var t = new FormattedText(m.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, muted, dpi);
            var pen = new Pen(muted, 1) { DashStyle = DashStyles.Dot };
            if (Horizontal)
            {
                var x = Math.Round(f * len) + 0.5;
                dc.DrawLine(pen, new Point(x, 0), new Point(x, thick + 3));
                dc.DrawText(t, new Point(Math.Clamp(x - t.Width / 2, 0, w - t.Width), thick + 3));
            }
            else
            {
                var y = Math.Round(h - f * len) + 0.5;
                dc.DrawLine(pen, new Point(0, y), new Point(thick + 6, y));
                dc.DrawText(t, new Point(thick + 9, Math.Clamp(y - t.Height / 2, 0, h - t.Height)));
            }
        }
        _ = text;
    }

    private static Rect Inflate(Rect r, double k) { r.Inflate(k, k); return r; }
}

/// <summary>
/// Thermometer: a tube that fills from its bulb, in the temperature scale's colour (blue cool → red hot → purple
/// critical), with 30/50/70/90 °C ticks. NaN = no sensor (empty, grey).
/// </summary>
public sealed class Thermometer : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Thermometer),
        new PropertyMetadata(double.NaN, (d, e) => ((Thermometer)d).OnValue((double)e.NewValue)));
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Thermometer),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get; set; } = 20;
    public double Maximum { get; set; } = 105;
    /// <summary>The 30/50/70/90 °C ticks on the right (needs about 70 px of width); off for small thermometers side by side.</summary>
    public bool ShowScale { get; set; } = true;

    private void OnValue(double v)
    {
        if (double.IsNaN(v) || !Motion.Enabled) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, v); return; }
        var from = (double)GetValue(ShownProperty);
        BeginAnimation(ShownProperty, new DoubleAnimation(double.IsNaN(from) ? Minimum : from, v, TimeSpan.FromMilliseconds(700))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public void Replay(TimeSpan delay)
    {
        if (!Motion.Enabled || double.IsNaN(Value)) return;
        BeginAnimation(ShownProperty, new DoubleAnimation(Minimum, Value, TimeSpan.FromMilliseconds(900)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 20 || h < 40) return;
        var track = TryFindResource("Brush.Inset") as Brush ?? Brushes.LightGray;
        var edge = TryFindResource("Brush.Border") as Brush ?? Brushes.Gray;
        var muted = TryFindResource("Brush.TextMuted") as Brush ?? Brushes.Gray;
        var font = TryFindResource("Font.Ui") as FontFamily ?? new FontFamily("Segoe UI");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double tube = ShowScale ? 14 : 10, bulb = ShowScale ? 26 : 20;
        var cx = ShowScale ? 14 + bulb / 2 : w / 2;
        var bulbCenter = new Point(cx, h - bulb / 2 - 1);
        var top = 4.0; var bottom = bulbCenter.Y - bulb / 2 + 4;
        var tubeRect = new Rect(cx - tube / 2, top, tube, bottom - top + 6);
        dc.DrawRoundedRectangle(track, new Pen(edge, 1), tubeRect, tube / 2, tube / 2);
        dc.DrawEllipse(track, new Pen(edge, 1), bulbCenter, bulb / 2, bulb / 2);
        var shown = (double)GetValue(ShownProperty);
        var color = double.IsNaN(shown) ? (TryFindResource("Brush.TextFaint") as SolidColorBrush)?.Color ?? Colors.Gray : TempScale.ColorAt(shown);
        var fill = new SolidColorBrush(color);
        double Y(double t) => bottom - Math.Clamp((t - Minimum) / (Maximum - Minimum), 0, 1) * (bottom - top - tube / 2);
        if (!double.IsNaN(shown))
        {
            var y = Y(shown);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(60, color.R, color.G, color.B)), null, new Rect(cx - tube / 2 - 3, y - 3, tube + 6, bottom - y + 12), tube / 2 + 3, tube / 2 + 3);
            dc.DrawRoundedRectangle(fill, null, new Rect(cx - tube / 2 + 3, y, tube - 6, bottom - y + 8), (tube - 6) / 2, (tube - 6) / 2);
        }
        dc.DrawEllipse(fill, null, bulbCenter, bulb / 2 - 3, bulb / 2 - 3);
        foreach (var t in ShowScale ? new[] { 30, 50, 70, 90 } : Array.Empty<int>())
        {
            var y = Math.Round(Y(t)) + 0.5;
            dc.DrawLine(new Pen(muted, 1), new Point(cx + tube / 2 + 4, y), new Point(cx + tube / 2 + 10, y));
            var ft = new FormattedText(t + "°", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, muted, dpi);
            dc.DrawText(ft, new Point(cx + tube / 2 + 13, y - ft.Height / 2));
        }
    }
}
