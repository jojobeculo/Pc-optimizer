using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FrameCore.UI.Infrastructure;

/// <summary>Stroke icon drawn from a 24×24 geometry (Lucide set, see Themes/Icons.xaml). Crisp at any DPI.</summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(Geometry), typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(Icon),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(nameof(StrokeWidth), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry? Glyph { get => (Geometry?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double StrokeWidth { get => (double)GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }

    public Icon() { Width = 18; Height = 18; SnapsToDevicePixels = true; }

    protected override void OnRender(DrawingContext dc)
    {
        if (Glyph == null || ActualWidth <= 0) return;
        var s = Math.Min(ActualWidth, ActualHeight) / 24.0;
        dc.PushTransform(new TranslateTransform((ActualWidth - 24 * s) / 2, (ActualHeight - 24 * s) / 2));
        dc.PushTransform(new ScaleTransform(s, s));
        var pen = new Pen(Foreground, StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, Glyph);
        dc.Pop(); dc.Pop();
    }
}

/// <summary>270° ring gauge with an animated sweep. Value in 0..1; NaN draws only the track ("unknown").</summary>
public sealed class GaugeRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(GaugeRing),
        new PropertyMetadata(double.NaN, OnValueChanged));
    private static readonly DependencyProperty DisplayedProperty = DependencyProperty.Register("Displayed", typeof(double), typeof(GaugeRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(GaugeRing),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(GaugeRing),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(GaugeRing),
        new FrameworkPropertyMetadata(Brushes.MediumSeaGreen, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    /// <summary>Sweeps again from zero (page shown again: the ring "fills up" in front of the user).</summary>
    public void Replay(TimeSpan delay)
    {
        var target = double.IsNaN(Value) ? 0 : Math.Clamp(Value, 0, 1);
        if (!Motion.Enabled || target <= 0) return;
        BeginAnimation(DisplayedProperty, new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(950))
        { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (GaugeRing)d;
        var v = (double)e.NewValue;
        var target = double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);
        if (!Motion.Enabled) { g.BeginAnimation(DisplayedProperty, null); g.SetValue(DisplayedProperty, target); return; }
        g.BeginAnimation(DisplayedProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(900)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        var r = (size - Thickness) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        const double start = 135, sweep = 270;
        var cap = PenLineCap.Round;
        dc.DrawGeometry(null, new Pen(Track, Thickness) { StartLineCap = cap, EndLineCap = cap }, Arc(c, r, start, sweep));
        var shown = (double)GetValue(DisplayedProperty);
        if (!double.IsNaN(Value) && shown > 0.002)
            dc.DrawGeometry(null, new Pen(Fill, Thickness) { StartLineCap = cap, EndLineCap = cap }, Arc(c, r, start, sweep * shown));
    }

    private static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
    {
        static Point P(Point c, double r, double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(P(c, r, startDeg), false, false);
            ctx.ArcTo(P(c, r, startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>Text drawn with an outline (Pro mode entry): the glyphs are filled with <see cref="Fill"/> and traced with <see cref="Stroke"/>.</summary>
public sealed class OutlinedText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(OutlinedText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(OutlinedText),
        new FrameworkPropertyMetadata(Brushes.DarkRed, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(OutlinedText),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(nameof(StrokeThickness), typeof(double), typeof(OutlinedText),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(nameof(FontSize), typeof(double), typeof(OutlinedText),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontWeightProperty = DependencyProperty.Register(nameof(FontWeight), typeof(FontWeight), typeof(OutlinedText),
        new FrameworkPropertyMetadata(FontWeights.Bold, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }

    private FormattedText Format()
    {
        var font = TryFindResource("Font.Display") as FontFamily ?? new FontFamily("Segoe UI");
        return new FormattedText(Text ?? "", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(font, FontStyles.Normal, FontWeight, FontStretches.Normal), FontSize, Fill, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    protected override Size MeasureOverride(Size available)
    {
        var f = Format();
        return new Size(f.WidthIncludingTrailingWhitespace + StrokeThickness * 2, f.Height + StrokeThickness * 2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var geo = Format().BuildGeometry(new Point(StrokeThickness, StrokeThickness));
        // Outline first (centred on the glyph edge), fill on top: the letters keep their full weight.
        dc.DrawGeometry(null, new Pen(Stroke, StrokeThickness * 2) { LineJoin = PenLineJoin.Round }, geo);
        dc.DrawGeometry(Fill, null, geo);
    }
}
