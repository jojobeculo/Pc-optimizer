using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FrameCore.UI.Infrastructure;

/// <summary>
/// Small, purposeful animations. They follow FrameCore's own "Reduce animations" setting only, not Windows "Animation
/// effects": FrameCore's own "Disable animations" tweak turns the Windows one off, and that used to silence the whole app
/// (2.3.1). Nothing ever delays a real operation: animations only decorate values that are already known.
/// </summary>
public static class Motion
{
    public static bool Enabled => (ForceOn || !Dialogs.Headless) && !UserReduced;
    /// <summary>The automated tour measures the real cost of the animations with this on.</summary>
    public static bool ForceOn { get; set; }
    /// <summary>"Reduce animations" in FrameCore's settings (2.3).</summary>
    public static bool UserReduced { get; set; }

    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    // ---------------------------------------------------------------- entrance (fade + 8 px rise)
    public static readonly DependencyProperty EnterProperty =
        DependencyProperty.RegisterAttached("Enter", typeof(int), typeof(Motion), new PropertyMetadata(-1, OnEnterChanged));
    public static void SetEnter(DependencyObject d, int order) => d.SetValue(EnterProperty, order);
    public static int GetEnter(DependencyObject d) => (int)d.GetValue(EnterProperty);

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || (int)e.NewValue < 0) return;
        fe.Loaded += (_, _) => PlayEnter(fe, GetEnter(fe) == Auto ? NextAutoOrder() : GetEnter(fe));
    }

    /// <summary>Enter = 99: the order follows the loading order, so cards appearing together settle one after the other.</summary>
    public const int Auto = 99;
    private static DateTime _lastAuto;
    private static int _autoIndex;
    private static int NextAutoOrder()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastAuto).TotalMilliseconds > 250) _autoIndex = 0;
        _lastAuto = now;
        return _autoIndex++;
    }

    public static void PlayEnter(FrameworkElement fe, int order = 0)
    {
        if (!Enabled) { fe.Opacity = 1; return; }
        var delay = TimeSpan.FromMilliseconds(Math.Min(order, 8) * 45);
        var t = new TranslateTransform(0, 8);
        fe.RenderTransform = t;
        fe.Opacity = 0;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = delay, EasingFunction = Ease };
        var rise = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(320)) { BeginTime = delay, EasingFunction = Ease };
        fe.BeginAnimation(UIElement.OpacityProperty, fade);
        t.BeginAnimation(TranslateTransform.YProperty, rise);
    }

    // ---------------------------------------------------------------- count-up of a number
    /// <summary>Animated numeric text: set CountTo (double, NaN = unknown) and CountFormat (e.g. "0", "0.0").</summary>
    public static readonly DependencyProperty CountToProperty =
        DependencyProperty.RegisterAttached("CountTo", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnCountToChanged));
    public static readonly DependencyProperty CountFormatProperty =
        DependencyProperty.RegisterAttached("CountFormat", typeof(string), typeof(Motion), new PropertyMetadata("0"));
    private static readonly DependencyProperty CountCurrentProperty =
        DependencyProperty.RegisterAttached("CountCurrent", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnCountCurrentChanged));

    public static void SetCountTo(DependencyObject d, double v) => d.SetValue(CountToProperty, v);
    public static double GetCountTo(DependencyObject d) => (double)d.GetValue(CountToProperty);
    public static void SetCountFormat(DependencyObject d, string v) => d.SetValue(CountFormatProperty, v);
    public static string GetCountFormat(DependencyObject d) => (string)d.GetValue(CountFormatProperty);

    private static void OnCountToChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        var target = (double)e.NewValue;
        if (double.IsNaN(target)) { tb.BeginAnimation(CountCurrentProperty, null); tb.Text = "—"; return; }
        if (!Enabled) { tb.BeginAnimation(CountCurrentProperty, null); tb.SetValue(CountCurrentProperty, target); Render(tb, target); return; }
        var from = (double)tb.GetValue(CountCurrentProperty);
        if (double.IsNaN((double)e.OldValue)) from = 0;
        tb.BeginAnimation(CountCurrentProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(650)) { EasingFunction = Ease });
    }

    private static void OnCountCurrentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => Render((TextBlock)d, (double)e.NewValue);

    /// <summary>Counts the number up again from zero (page shown again).</summary>
    public static void ReplayCount(TextBlock tb, TimeSpan delay)
    {
        var target = GetCountTo(tb);
        if (!Enabled || double.IsNaN(target)) return;
        tb.BeginAnimation(CountCurrentProperty, new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(700)) { BeginTime = delay, EasingFunction = Ease });
    }
    private static void Render(TextBlock tb, double v) => tb.Text = v.ToString(GetCountFormat(tb), CultureInfo.CurrentCulture);

    // ---------------------------------------------------------------- horizontal bar growing to a fraction
    public static readonly DependencyProperty FractionProperty =
        DependencyProperty.RegisterAttached("Fraction", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnFractionChanged));
    public static void SetFraction(DependencyObject d, double v) => d.SetValue(FractionProperty, v);
    public static double GetFraction(DependencyObject d) => (double)d.GetValue(FractionProperty);

    private static void OnFractionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        var target = double.IsNaN((double)e.NewValue) ? 0 : Math.Clamp((double)e.NewValue, 0, 1);
        if (fe.RenderTransform is not ScaleTransform st) { st = new ScaleTransform(0, 1); fe.RenderTransform = st; fe.RenderTransformOrigin = new Point(0, 0.5); }
        if (!Enabled) { st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.ScaleX = target; return; }
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(600)) { EasingFunction = Ease });
    }

    // ---------------------------------------------------------------- vertical bar growing to a fraction (charts)
    public static readonly DependencyProperty FractionYProperty =
        DependencyProperty.RegisterAttached("FractionY", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnFractionYChanged));
    public static void SetFractionY(DependencyObject d, double v) => d.SetValue(FractionYProperty, v);
    public static double GetFractionY(DependencyObject d) => (double)d.GetValue(FractionYProperty);

    private static void OnFractionYChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        var target = double.IsNaN((double)e.NewValue) ? 0 : Math.Clamp((double)e.NewValue, 0.02, 1);
        if (fe.RenderTransform is not ScaleTransform st) { st = new ScaleTransform(1, 0); fe.RenderTransform = st; fe.RenderTransformOrigin = new Point(0.5, 1); }
        if (!Enabled) { st.BeginAnimation(ScaleTransform.ScaleYProperty, null); st.ScaleY = target; return; }
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(600)) { EasingFunction = Ease });
    }
}

public static class MotionReplay
{
    /// <summary>
    /// Every time a page (or a tab of a page) comes into view, its gauges and charts start again from zero: rings sweep,
    /// bars grow, numbers count up, curves draw themselves from the left, progress bars fill. Only what is visible plays,
    /// one after the other (40 ms apart), and nothing plays when animations are reduced.
    /// </summary>
    public static void Replay(DependencyObject root)
    {
        if (!Motion.Enabled || root == null) return;
        var order = 0;
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is UIElement { IsVisible: false }) continue;
            var delay = TimeSpan.FromMilliseconds(Math.Min(order, 10) * 40);
            switch (d)
            {
                case GaugeRing ring: ring.Replay(delay); order++; break;
                case SparkChart chart: chart.Replay(delay); order++; break;
                case LevelMeter meter: meter.Replay(delay); order++; break;
                case Thermometer thermo: thermo.Replay(delay); order++; break;
                case ProgressBar bar when !bar.IsIndeterminate && bar.Value > 0:
                    if (bar.Template?.FindName("PART_Indicator", bar) is FrameworkElement ind)
                    {
                        var st = new ScaleTransform(0, 1);
                        ind.RenderTransformOrigin = new Point(0, 0.5);
                        ind.RenderTransform = st;
                        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                        order++;
                    }
                    break;
                case TextBlock tb when !double.IsNaN(Motion.GetCountTo(tb)):
                    Motion.ReplayCount(tb, delay); order++; break;
                case FrameworkElement fe when !double.IsNaN(Motion.GetFraction(fe)) && fe.RenderTransform is ScaleTransform sx:
                    sx.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, Math.Clamp(Motion.GetFraction(fe), 0, 1), TimeSpan.FromMilliseconds(650)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                    order++; break;
                case FrameworkElement fe when !double.IsNaN(Motion.GetFractionY(fe)) && fe.RenderTransform is ScaleTransform sy:
                    sy.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, Math.Clamp(Motion.GetFractionY(fe), 0.02, 1), TimeSpan.FromMilliseconds(650)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                    order++; break;
            }
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (var i = n - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
    }

    /// <summary>Tabs of a page (Style "Tab"): replay the page once the new section is laid out.</summary>
    public static void RegisterTabReplay()
    {
        EventManager.RegisterClassHandler(typeof(RadioButton), ToggleButton.CheckedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is not RadioButton rb || !rb.IsLoaded || rb.Style == null || !ReferenceEquals(rb.Style, Application.Current.TryFindResource("Tab"))) return;
            DependencyObject? p = rb;
            while (p != null && p is not UserControl) p = VisualTreeHelper.GetParent(p);
            if (p != null) rb.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Replay(p));
        }));
    }
}

/// <summary>Page host that cross-fades and slides content when the page changes.</summary>
public sealed class TransitionContentControl : ContentControl
{
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (!Motion.Enabled) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => MotionReplay.Replay(this));
        var t = new TranslateTransform(14, 0);
        RenderTransform = t;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}

/// <summary>Scrolls the page so an element comes into view under the floating top bar, gliding when animations are on.</summary>
public static class SmoothScroll
{
    public static void To(FrameworkElement target, double topMargin = 96)
    {
        var scroller = FindScroller(target);
        if (scroller == null) { target.BringIntoView(); return; }
        double goal;
        try { goal = target.TransformToAncestor(scroller).Transform(new Point(0, 0)).Y + scroller.VerticalOffset - topMargin; }
        catch (InvalidOperationException) { target.BringIntoView(); return; }
        goal = Math.Clamp(goal, 0, scroller.ScrollableHeight);
        if (!Motion.Enabled) { scroller.ScrollToVerticalOffset(goal); return; }
        var start = scroller.VerticalOffset;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, clock.ElapsedMilliseconds / 480.0);
            var k = 1 - Math.Pow(1 - t, 3);
            scroller.ScrollToVerticalOffset(start + (goal - start) * k);
            if (t >= 1) timer.Stop();
        };
        timer.Start();
    }

    private static ScrollViewer? FindScroller(DependencyObject d)
    {
        for (var p = VisualTreeHelper.GetParent(d); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is ScrollViewer sv) return sv;
        return null;
    }
}
