using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FrameCore.UI.Infrastructure;

/// <summary>
/// Lightweight area/line chart drawn in OnRender (no charting dependency). Bind Values to a new array to refresh.
/// Hovering shows the value under the mouse and how long ago it was measured; HeatScale colours the curve with the
/// temperature scale (blue → purple) instead of a single colour.
/// Live charts glide (<see cref="Flow"/>): when a new sample arrives the picture first stays where it is, then slides one
/// step to the left over the time until the next sample, so the curve moves continuously instead of jumping every second.
/// The slide is an animated transform the render thread applies: the curve itself is drawn once per sample.
/// </summary>
public sealed class SparkChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(SparkChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((SparkChart)d).OnValuesChanged(e.OldValue as IReadOnlyList<double>, e.NewValue as IReadOnlyList<double>)));
    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(nameof(Flow), typeof(bool), typeof(SparkChart),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Continuous glide between samples, with a live dot on the newest value (on by default; off = still picture).</summary>
    public bool Flow { get => (bool)GetValue(FlowProperty); set => SetValue(FlowProperty, value); }
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(nameof(AutoScale), typeof(bool), typeof(SparkChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HeatScaleProperty = DependencyProperty.Register(nameof(HeatScale), typeof(bool), typeof(SparkChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Share of the width drawn (0 → 1): the curve draws itself from the left when its page is shown.</summary>
    public static readonly DependencyProperty RevealProperty = DependencyProperty.Register(nameof(Reveal), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Reveal { get => (double)GetValue(RevealProperty); set => SetValue(RevealProperty, value); }

    public void Replay(TimeSpan delay)
    {
        if (!Motion.Enabled) return;
        BeginAnimation(RevealProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(800))
        { BeginTime = delay, EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
    }

    /// <summary>Soft halo under the line, drawn as a wide translucent stroke (no shader effect: free to render).</summary>
    public static readonly DependencyProperty GlowProperty = DependencyProperty.Register(nameof(Glow), typeof(bool), typeof(SparkChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Glow { get => (bool)GetValue(GlowProperty); set => SetValue(GlowProperty, value); }
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(nameof(StrokeThickness), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(1.6, FrameworkPropertyMetadataOptions.AffectsRender));
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(nameof(Capacity), typeof(int), typeof(SparkChart),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(nameof(Unit), typeof(string), typeof(SparkChart),
        new FrameworkPropertyMetadata(" %"));
    public static readonly DependencyProperty SecondsPerSampleProperty = DependencyProperty.Register(nameof(SecondsPerSample), typeof(double), typeof(SparkChart),
        new FrameworkPropertyMetadata(1.0));
    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(nameof(ValueFormat), typeof(string), typeof(SparkChart),
        new FrameworkPropertyMetadata("0"));
    public static readonly DependencyProperty TimeModeProperty = DependencyProperty.Register(nameof(TimeMode), typeof(string), typeof(SparkChart),
        new FrameworkPropertyMetadata("ago"));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public bool AutoScale { get => (bool)GetValue(AutoScaleProperty); set => SetValue(AutoScaleProperty, value); }
    public bool HeatScale { get => (bool)GetValue(HeatScaleProperty); set => SetValue(HeatScaleProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }
    /// <summary>Unit appended to the hovered value (" %", " °C", " FPS"…).</summary>
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public double SecondsPerSample { get => (double)GetValue(SecondsPerSampleProperty); set => SetValue(SecondsPerSampleProperty, value); }
    public string ValueFormat { get => (string)GetValue(ValueFormatProperty); set => SetValue(ValueFormatProperty, value); }
    /// <summary>"ago" (live chart: "12 s ago"), "elapsed" (recorded measurement: "at 12 s") or "none" (value only).</summary>
    public string TimeMode { get => (string)GetValue(TimeModeProperty); set => SetValue(TimeModeProperty, value); }

    private int _hover = -1;

    private (double min, double max) Scale(IReadOnlyList<double> values)
    {
        var min = Minimum;
        var max = AutoScale ? Math.Max(min + 1e-6, values.Where(v => !double.IsNaN(v)).DefaultIfEmpty(min + 1).Max() * 1.15) : Math.Max(min + 1e-6, Maximum);
        return (min, max);
    }

    // Gliding chart: one extra step on the left (the oldest point starts just outside, so the slide never shows an empty
    // edge) and a small margin on the right for the live dot.
    private bool Gliding => Flow && Motion.Enabled;
    private double RightPad => Gliding ? Math.Ceiling(StrokeThickness * 2.6) : 0;
    private double StepX(int count) => (ActualWidth - RightPad) / Math.Max(1, Math.Max(Capacity, count) - 1 - (Gliding ? 1 : 0));
    private double OffsetX(int count) => (Math.Max(Capacity, count) - count - (Gliding ? 1 : 0)) * StepX(count);

    private readonly TranslateTransform _slide = new();
    private long _lastSampleTicks;

    private static bool Same(double a, double b) => (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) < 1e-9;

    /// <summary>New array = previous one plus one sample (dropping the oldest when full)?</summary>
    private static bool OneSampleLater(IReadOnlyList<double> old, IReadOnlyList<double> now) =>
        old.Count >= 2 && now.Count >= 3 && (now.Count == old.Count || now.Count == old.Count + 1)
        && Same(now[^2], old[^1]) && Same(now[^3], old[^2]);

    private void OnValuesChanged(IReadOnlyList<double>? old, IReadOnlyList<double>? now)
    {
        var t = System.Diagnostics.Stopwatch.GetTimestamp();
        var interval = _lastSampleTicks == 0 ? 1.0 : (t - _lastSampleTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
        _lastSampleTicks = t;
        if (!Gliding || old == null || now == null || ActualWidth <= 0 || !OneSampleLater(old, now))
        {
            _slide.BeginAnimation(TranslateTransform.XProperty, null);
            _slide.X = 0;
            return;
        }
        var step = StepX(now.Count);
        // Keep the picture exactly where it is (whatever is left of the previous glide + the step the new sample adds),
        // then glide to rest in the time the next sample is expected to take.
        var from = Math.Min(_slide.X + step, step * 2);
        var duration = TimeSpan.FromSeconds(Math.Clamp(interval, 0.3, 3.0));
        var glide = new System.Windows.Media.Animation.DoubleAnimation(from, 0, duration);
        // A few pixels per second: 30 frames a second is already continuous to the eye and halves the cost.
        System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(glide, 30);
        _slide.BeginAnimation(TranslateTransform.XProperty, glide);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        if (w <= 2 || h <= 2) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (GridBrush != null)
        {
            var gp = new Pen(GridBrush, 1);
            for (var i = 1; i < 4; i++) dc.DrawLine(gp, new Point(0, Math.Round(h * i / 4) + 0.5), new Point(w, Math.Round(h * i / 4) + 0.5));
        }
        var values = Values;
        if (values == null || values.Count < 2 || values.All(double.IsNaN)) return;
        var reveal = Math.Clamp(Reveal, 0, 1);
        if (reveal <= 0) return;
        var glide = Gliding;
        if (reveal < 1) dc.PushClip(new RectangleGeometry(new Rect(-20, -20, w * reveal + 20, h + 40)));
        if (glide) { dc.PushClip(new RectangleGeometry(new Rect(0, -30, w, h + 60))); dc.PushTransform(_slide); }
        try { DrawSeries(dc, values, w, h); }
        finally
        {
            if (glide) { dc.Pop(); dc.Pop(); }
            if (reveal < 1) dc.Pop();
        }
        DrawHover(dc, values, w, h);
    }

    private void DrawSeries(DrawingContext dc, IReadOnlyList<double> values, double w, double h)
    {
        var (min, max) = Scale(values);
        var step = StepX(values.Count);
        var offset = OffsetX(values.Count);
        double Y(double v) => h - Math.Clamp((v - min) / (max - min), 0, 1) * (h - 2) - 1;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            var open = false;
            for (var i = 0; i < values.Count; i++)
            {
                if (double.IsNaN(values[i])) { open = false; continue; }
                var p = new Point(offset + i * step, Y(values[i]));
                if (!open) { ctx.BeginFigure(p, false, false); open = true; } else ctx.LineTo(p, true, true);
            }
        }
        geo.Freeze();
        var stroke = HeatScale ? TempScale.Vertical(min, max, h) : Stroke;
        var fill = HeatScale ? TempScale.Vertical(min, max, h, 0x30) : Fill;
        // Area under the most recent unbroken run of values (a missing sample early on no longer removes the whole fill).
        var first = values.Count - 1;
        while (first > 0 && !double.IsNaN(values[first - 1])) first--;
        if (fill != null && !double.IsNaN(values[^1]) && values.Count - first >= 2)
        {
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(offset + first * step, h), true, true);
                for (var i = first; i < values.Count; i++) ctx.LineTo(new Point(offset + i * step, Y(values[i])), true, true);
                ctx.LineTo(new Point(offset + (values.Count - 1) * step, h), true, true);
            }
            area.Freeze();
            dc.DrawGeometry(fill, null, area);
        }
        if (Glow && stroke is SolidColorBrush sc)
        {
            var halo = new SolidColorBrush(sc.Color) { Opacity = 0.16 };
            dc.DrawGeometry(null, new Pen(halo, StrokeThickness * 5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
            var inner = new SolidColorBrush(sc.Color) { Opacity = 0.28 };
            dc.DrawGeometry(null, new Pen(inner, StrokeThickness * 2.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        }
        dc.DrawGeometry(null, new Pen(stroke, HeatScale ? Math.Max(2.2, StrokeThickness) : StrokeThickness) { LineJoin = PenLineJoin.Round }, geo);

        // Live dot on the newest value (gliding charts): it slides in from the right edge with the curve.
        if (Gliding && !double.IsNaN(values[^1]))
        {
            var p = new Point(offset + (values.Count - 1) * step, Y(values[^1]));
            var dot = HeatScale ? TempScale.BrushAt(values[^1]) : stroke as SolidColorBrush ?? Brushes.Gray;
            var halo = new SolidColorBrush(dot.Color) { Opacity = 0.22 };
            dc.DrawEllipse(halo, null, p, StrokeThickness * 2.6, StrokeThickness * 2.6);
            dc.DrawEllipse(dot, null, p, StrokeThickness * 1.3, StrokeThickness * 1.3);
        }

    }

    /// <summary>Hover: vertical guide, dot on the value under the mouse and its value floating above it (drawn outside the glide clip).</summary>
    private void DrawHover(DrawingContext dc, IReadOnlyList<double> values, double w, double h)
    {
        if (_hover < 0 || _hover >= values.Count || double.IsNaN(values[_hover])) return;
        var (min, max) = Scale(values);
        var x = OffsetX(values.Count) + _hover * StepX(values.Count) + (Gliding ? _slide.X : 0);
        var y = h - Math.Clamp((values[_hover] - min) / (max - min), 0, 1) * (h - 2) - 1;
        var guide = GridBrush ?? Brushes.Gray;
        dc.DrawLine(new Pen(guide, 1) { DashStyle = DashStyles.Dash }, new Point(x, 0), new Point(x, h));
        var dotBrush = HeatScale ? TempScale.BrushAt(values[_hover]) : (Stroke as SolidColorBrush ?? Brushes.Gray);
        var at = new Point(x, y);
        dc.DrawEllipse(Brushes.White, new Pen(dotBrush, 2.2), at, 4, 4);
        var (value, when) = TipParts();
        var tiny = h < 48;
        ChartBubble.Draw(dc, this, at, value, when, dotBrush, tiny ? -170 : -4, tiny ? w + 170 : w + 4);
    }

    private (string Value, string? When) TipParts()
    {
        var values = Values;
        if (values == null || _hover < 0 || _hover >= values.Count || double.IsNaN(values[_hover])) return ("", null);
        var text = values[_hover].ToString(ValueFormat, CultureInfo.CurrentCulture) + Unit;
        if (TimeMode == "none") return (text, null);
        if (TimeMode == "elapsed")
            return (text, FrameCore.Core.Localization.Loc.T("chart.atSecond", Math.Round(_hover * SecondsPerSample).ToString("0", CultureInfo.CurrentCulture)));
        var ago = (values.Count - 1 - _hover) * SecondsPerSample;
        var when = ago < 1 ? FrameCore.Core.Localization.Loc.T("chart.now")
                 : ago < 120 ? FrameCore.Core.Localization.Loc.T("chart.secondsAgo", Math.Round(ago).ToString("0", CultureInfo.CurrentCulture))
                 : ago < 7200 ? FrameCore.Core.Localization.Loc.T("chart.minutesAgo", (ago / 60).ToString("0", CultureInfo.CurrentCulture))
                 : DateTime.Now.AddSeconds(-ago).ToString("t", CultureInfo.CurrentCulture);
        return (text, when);
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var values = Values;
        if (values == null || values.Count < 2) return;
        var step = StepX(values.Count);
        var i = (int)Math.Round((e.GetPosition(this).X - _slide.X - OffsetX(values.Count)) / Math.Max(1e-6, step));
        i = Math.Clamp(i, 0, values.Count - 1);
        if (i != _hover) { _hover = i; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        InvalidateVisual();
    }
}

public sealed class ChartSeries
{
    public string Name { get; set; } = "";
    public Brush Brush { get; set; } = Brushes.MediumPurple;
    public IReadOnlyList<double> Values { get; set; } = Array.Empty<double>();
}

/// <summary>Multi-series line chart with min/max labels and category labels (benchmark history).</summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(nameof(Series), typeof(IReadOnlyList<ChartSeries>), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(nameof(Labels), typeof(IReadOnlyList<string>), typeof(LineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(nameof(TextBrush), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<ChartSeries>? Series { get => (IReadOnlyList<ChartSeries>?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public IReadOnlyList<string>? Labels { get => (IReadOnlyList<string>?)GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    private FormattedText Text(string s) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        var series = Series;
        double w = ActualWidth, h = ActualHeight;
        if (series == null || series.Count == 0 || w < 50 || h < 40) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var all = series.SelectMany(s => s.Values).Where(v => !double.IsNaN(v)).ToList();
        if (all.Count == 0) return;
        double min = Math.Min(0, all.Min()), max = all.Max() * 1.1;
        if (max - min < 1e-6) max = min + 1;
        const double left = 44, bottom = 20, top = 6;
        var plotW = w - left - 8; var plotH = h - bottom - top;
        var gp = new Pen(GridBrush, 1);
        for (var i = 0; i <= 4; i++)
        {
            var y = top + plotH * i / 4;
            dc.DrawLine(gp, new Point(left, Math.Round(y) + 0.5), new Point(w - 8, Math.Round(y) + 0.5));
            var v = max - (max - min) * i / 4;
            var t = Text(v.ToString(v >= 100 ? "0" : "0.0", CultureInfo.CurrentCulture));
            dc.DrawText(t, new Point(left - 6 - t.Width, y - t.Height / 2));
        }
        var n = series.Max(s => s.Values.Count);
        if (n == 0) return;
        double X(int i) => left + (n == 1 ? plotW / 2 : plotW * i / (n - 1));
        double Y(double v) => top + plotH - (v - min) / (max - min) * plotH;
        foreach (var s in series)
        {
            var pen = new Pen(s.Brush, 2) { LineJoin = PenLineJoin.Round };
            for (var i = 0; i < s.Values.Count; i++)
            {
                if (i > 0) dc.DrawLine(pen, new Point(X(i - 1), Y(s.Values[i - 1])), new Point(X(i), Y(s.Values[i])));
                dc.DrawEllipse(s.Brush, null, new Point(X(i), Y(s.Values[i])), 3, 3);
            }
        }
        if (Labels != null)
            for (var i = 0; i < Math.Min(n, Labels.Count); i++)
            {
                if (n > 8 && i % (n / 8 + 1) != 0) continue;
                var t = Text(Labels[i]);
                dc.DrawText(t, new Point(Math.Clamp(X(i) - t.Width / 2, left, w - t.Width), h - bottom + 4));
            }
        _plot = (left, plotW, n);
        if (_hover >= 0 && _hover < n)
        {
            var x = X(_hover);
            dc.DrawLine(new Pen(GridBrush, 1) { DashStyle = DashStyles.Dash }, new Point(x, top), new Point(x, top + plotH));
            var shown = series.Where(se => _hover < se.Values.Count && !double.IsNaN(se.Values[_hover])).ToList();
            foreach (var se in shown) dc.DrawEllipse(Brushes.White, new Pen(se.Brush, 2), new Point(x, Y(se.Values[_hover])), 4.5, 4.5);
            if (shown.Count > 0)
            {
                var first = shown.OrderBy(se => Y(se.Values[_hover])).First();
                var value = string.Join("   ", shown.Select(se => (string.IsNullOrEmpty(se.Name) ? "" : se.Name + " ") + se.Values[_hover].ToString(se.Values[_hover] >= 100 ? "0" : "0.0", CultureInfo.CurrentCulture)));
                ChartBubble.Draw(dc, this, new Point(x, Y(first.Values[_hover])), value, Labels != null && _hover < Labels.Count ? Labels[_hover] : null, first.Brush, 0, w);
            }
        }
    }

    private (double Left, double Width, int Count) _plot;
    private int _hover = -1;

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_plot.Count < 1) return;
        var x = e.GetPosition(this).X;
        var i = _plot.Count == 1 ? 0 : (int)Math.Round((x - _plot.Left) / Math.Max(1e-6, _plot.Width) * (_plot.Count - 1));
        i = Math.Clamp(i, 0, _plot.Count - 1);
        if (i != _hover) { _hover = i; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        InvalidateVisual();
    }
}

/// <summary>
/// Benchmark repetitions as dots on one axis, with the median (line) and the 95 % confidence interval (band).
/// Hovering a dot shows its value.
/// </summary>
public sealed class SamplePlot : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(nameof(Samples), typeof(IReadOnlyList<double>), typeof(SamplePlot),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MedianProperty = DependencyProperty.Register(nameof(Median), typeof(double), typeof(SamplePlot),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LowProperty = DependencyProperty.Register(nameof(Low), typeof(double), typeof(SamplePlot),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HighProperty = DependencyProperty.Register(nameof(High), typeof(double), typeof(SamplePlot),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DotBrushProperty = DependencyProperty.Register(nameof(DotBrush), typeof(Brush), typeof(SamplePlot),
        new FrameworkPropertyMetadata(Brushes.MediumSeaGreen, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BandBrushProperty = DependencyProperty.Register(nameof(BandBrush), typeof(Brush), typeof(SamplePlot),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AxisBrushProperty = DependencyProperty.Register(nameof(AxisBrush), typeof(Brush), typeof(SamplePlot),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(nameof(Unit), typeof(string), typeof(SamplePlot),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Samples { get => (IReadOnlyList<double>?)GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    public double Median { get => (double)GetValue(MedianProperty); set => SetValue(MedianProperty, value); }
    public double Low { get => (double)GetValue(LowProperty); set => SetValue(LowProperty, value); }
    public double High { get => (double)GetValue(HighProperty); set => SetValue(HighProperty, value); }
    public Brush DotBrush { get => (Brush)GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }
    public Brush? BandBrush { get => (Brush?)GetValue(BandBrushProperty); set => SetValue(BandBrushProperty, value); }
    public Brush AxisBrush { get => (Brush)GetValue(AxisBrushProperty); set => SetValue(AxisBrushProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    private (double min, double max) _range;
    private int _hover = -1;

    private (double min, double max) Range(IReadOnlyList<double> s)
    {
        var all = s.Concat(new[] { Low, High, Median }).Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToList();
        var min = all.Min(); var max = all.Max();
        var pad = Math.Max((max - min) * 0.12, Math.Abs(max) * 0.01 + 1e-9);
        return (min - pad, max + pad);
    }

    private double X(double v, double w) => 8 + (v - _range.min) / Math.Max(1e-12, _range.max - _range.min) * (w - 16);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Math.Max(0, w), Math.Max(0, h)));
        var s = Samples;
        if (s == null || s.Count == 0 || w < 40 || h < 24) return;
        _range = Range(s);
        var mid = Math.Round((h - 16) / 2) + 0.5;
        if (BandBrush != null && !double.IsNaN(Low) && !double.IsNaN(High))
            dc.DrawRoundedRectangle(BandBrush, null, new Rect(new Point(X(Low, w), mid - 9), new Point(X(High, w), mid + 9)), 4, 4);
        dc.DrawLine(new Pen(AxisBrush, 1), new Point(8, mid), new Point(w - 8, mid));
        for (var i = 0; i < s.Count; i++)
        {
            // Small vertical offsets keep identical values visible.
            var y = mid + (i % 3 - 1) * 4;
            dc.DrawEllipse(DotBrush, null, new Point(X(s[i], w), y), 3.6, 3.6);
        }
        if (!double.IsNaN(Median))
        {
            var x = Math.Round(X(Median, w)) + 0.5;
            dc.DrawLine(new Pen(AxisBrush, 2), new Point(x, mid - 12), new Point(x, mid + 12));
        }
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(System.Windows.Controls.Control.FontFamilyProperty.DefaultMetadata.DefaultValue as FontFamily ?? new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        FormattedText T(double v) => new(v.ToString(Math.Abs(v) >= 100 ? "N0" : "N1", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 11, AxisBrush, dpi);
        var lo = T(s.Min()); var hi = T(s.Max());
        dc.DrawText(lo, new Point(Math.Max(0, X(s.Min(), w) - lo.Width / 2), h - 14));
        dc.DrawText(hi, new Point(Math.Min(w - hi.Width, X(s.Max(), w) - hi.Width / 2), h - 14));
        if (_hover >= 0 && _hover < s.Count)
        {
            var at = new Point(X(s[_hover], w), mid + (_hover % 3 - 1) * 4);
            dc.DrawEllipse(Brushes.White, new Pen(DotBrush, 2), at, 5, 5);
            ChartBubble.Draw(dc, this, at, s[_hover].ToString(Math.Abs(s[_hover]) >= 100 ? "N0" : "N2", CultureInfo.CurrentCulture) + (string.IsNullOrEmpty(Unit) ? "" : " " + Unit),
                FrameCore.Core.Localization.Loc.T("chart.run", _hover + 1), DotBrush, -4, w + 4);
        }
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var s = Samples;
        if (s == null || s.Count == 0) return;
        var x = e.GetPosition(this).X;
        var best = 0;
        for (var i = 1; i < s.Count; i++) if (Math.Abs(X(s[i], ActualWidth) - x) < Math.Abs(X(s[best], ActualWidth) - x)) best = i;
        if (best != _hover) { _hover = best; InvalidateVisual(); }
    }
}

/// <summary>
/// Floating value label drawn by the charts next to the hovered point: the value in bold, when it was measured below.
/// Placed above the point when there is room, else below, else beside it (tiny charts in the top bar).
/// </summary>
public static class ChartBubble
{
    public static void Draw(DrawingContext dc, FrameworkElement owner, Point at, string value, string? detail, Brush accent, double minX, double maxX)
    {
        var dpi = VisualTreeHelper.GetDpi(owner).PixelsPerDip;
        var font = owner.TryFindResource("Font.Ui") as FontFamily ?? new FontFamily("Segoe UI");
        var text = owner.TryFindResource("Brush.Text") as Brush ?? Brushes.Black;
        var muted = owner.TryFindResource("Brush.TextMuted") as Brush ?? Brushes.Gray;
        var card = owner.TryFindResource("Brush.Card") as Brush ?? Brushes.White;
        var edge = owner.TryFindResource("Brush.BorderStrong") as Brush ?? Brushes.LightGray;
        var v = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13, text, dpi);
        var d = string.IsNullOrEmpty(detail) ? null
            : new FormattedText(detail, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 11, muted, dpi);
        const double padX = 9, padY = 5, mark = 3;
        var bw = Math.Max(v.Width, d?.Width ?? 0) + padX * 2 + mark + 4;
        var bh = v.Height + (d?.Height ?? 0) + padY * 2;
        var h = owner.ActualHeight;
        double x, y;
        if (at.Y - bh - 10 >= -6) { x = at.X - bw / 2; y = at.Y - bh - 10; }
        else if (at.Y + 10 + bh <= h + 6) { x = at.X - bw / 2; y = at.Y + 10; }
        else { x = at.X - bw - 12; y = h / 2 - bh / 2; if (x < minX) x = at.X + 12; }
        x = Math.Clamp(x, minX, Math.Max(minX, maxX - bw));
        var box = new Rect(x, y, bw, bh);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(40, 30, 20, 10)), null, new Rect(box.X, box.Y + 2, box.Width, box.Height), 7, 7);
        dc.DrawRoundedRectangle(card, new Pen(edge, 1), box, 7, 7);
        dc.DrawRoundedRectangle(accent, null, new Rect(box.X + padX - 2, box.Y + padY + 2, mark, bh - padY * 2 - 4), 1.5, 1.5);
        dc.DrawText(v, new Point(box.X + padX + mark + 4, box.Y + padY));
        if (d != null) dc.DrawText(d, new Point(box.X + padX + mark + 4, box.Y + padY + v.Height));
    }
}
