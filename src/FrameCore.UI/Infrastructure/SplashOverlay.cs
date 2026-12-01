using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using FrameCore.Core.Localization;

namespace FrameCore.UI.Infrastructure;

/// <summary>
/// Opening of the app: the three frames of the mark fly in and weave together over soft colour clouds, the name
/// appears; when the window is ready the frames fly apart in every direction and the clouds open onto the app.
/// Everything is driven by two numbers (<see cref="Intro"/>, <see cref="Exit"/>, 0 → 1) so any moment can be drawn
/// exactly (the automated tour pictures it). Skipped entirely when animations are reduced.
/// </summary>
public sealed class SplashOverlay : Grid
{
    public static readonly DependencyProperty IntroProperty = DependencyProperty.Register(nameof(Intro), typeof(double), typeof(SplashOverlay),
        new PropertyMetadata(0.0, (d, _) => ((SplashOverlay)d).Update()));
    public static readonly DependencyProperty ExitProperty = DependencyProperty.Register(nameof(Exit), typeof(double), typeof(SplashOverlay),
        new PropertyMetadata(0.0, (d, _) => ((SplashOverlay)d).Update()));
    public double Intro { get => (double)GetValue(IntroProperty); set => SetValue(IntroProperty, value); }
    public double Exit { get => (double)GetValue(ExitProperty); set => SetValue(ExitProperty, value); }

    private readonly Border _paper = new();
    private readonly BrandMark _mark = new() { Width = 270, Height = 270 };
    private readonly TextBlock _name = new() { Text = "FrameCore", FontSize = 46, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _tag = new() { FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel _words = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly (Ellipse Shape, TranslateTransform Move, double X, double Y)[] _clouds;

    // Direction each frame comes from / leaves to (degrees), and how it turns.
    private static readonly double[] Heading = [-100, 20, 140];
    private static readonly double[] Spin = [-150, 120, -110];

    public SplashOverlay()
    {
        IsHitTestVisible = true;
        ClipToBounds = true;
        _paper.SetResourceReference(Border.BackgroundProperty, "Brush.Bg0");
        Children.Add(_paper);

        // Small colour clouds around the mark on a white page: radial gradients (soft like a blur, but free to draw and move).
        (string Color, double X, double Y, double Size)[] clouds =
            [("#FF8A3D", -250, -150, 460), ("#4D94FF", 270, -70, 440), ("#A57BFF", -110, 200, 480), ("#12A89A", 280, 210, 320)];
        _clouds = new (Ellipse, TranslateTransform, double, double)[clouds.Length];
        for (var i = 0; i < clouds.Length; i++)
        {
            var c = clouds[i];
            var t = new TranslateTransform(c.X, c.Y);
            var col = (Color)ColorConverter.ConvertFromString(c.Color);
            var fill = new RadialGradientBrush
            {
                // Gaussian-like fall-off: no visible disc edge.
                GradientStops =
                {
                    new GradientStop(col, 0), new GradientStop(Color.FromArgb(190, col.R, col.G, col.B), 0.25),
                    new GradientStop(Color.FromArgb(100, col.R, col.G, col.B), 0.5), new GradientStop(Color.FromArgb(32, col.R, col.G, col.B), 0.75),
                    new GradientStop(Color.FromArgb(0, col.R, col.G, col.B), 1),
                },
            };
            fill.Freeze();
            var e = new Ellipse
            {
                Width = c.Size, Height = c.Size, Fill = fill,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = t, IsHitTestVisible = false,
                // Drawn once into a bitmap, then only moved and faded: a soft gradient costs nothing per frame.
                CacheMode = new BitmapCache(),
            };
            _clouds[i] = (e, t, c.X, c.Y);
            Children.Add(e);
        }

        _name.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Display");
        _name.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        _tag.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        _tag.Text = Loc.T("splash.tagline");
        _name.RenderTransform = new TranslateTransform();
        _words.Children.Add(_name);
        _words.Children.Add(_tag);
        var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        center.Children.Add(_mark);
        center.Children.Add(_words);
        Children.Add(center);
        // The blurred glows likewise: blurred once, then turned, scaled and faded as bitmaps.
        // (The mark is drawn in 100-unit space and enlarged 2.7 times by its Viewbox: cached at 3x so it stays smooth.)
        foreach (var glow in _mark.GlowElements) if (glow != null) glow.CacheMode = new BitmapCache(3);
        // The ribbons too, at 4x (sharp up to 150 % display scaling): only turned, scaled and faded while they weave.
        foreach (var frame in _mark.FrameElements) if (frame != null) frame.CacheMode = new BitmapCache(4);
        Update();
    }

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    private static double EaseOutBack(double t) { const double c1 = 1.4, c3 = c1 + 1; return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2); }
    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);
    private static double EaseInCubic(double t) => t * t * t;

    private void Update()
    {
        double intro = Intro, exit = Exit;
        for (var i = 0; i < 3; i++)
        {
            var p = Clamp01((intro - i * 0.12) / 0.7);
            var arrive = EaseOutBack(p);
            var leave = EaseInCubic(Clamp01((exit - i * 0.07) / 0.78));
            var a = Heading[i] * Math.PI / 180;
            var far = (1 - arrive) * 120 + leave * 260;           // mark units (the mark is 100 wide)
            var (s, r, m) = _mark.Transforms[i];
            m.X = Math.Cos(a) * far; m.Y = Math.Sin(a) * far;
            r.Angle = (1 - arrive) * Spin[i] + leave * -Spin[i] * 0.8;
            var scale = (0.55 + 0.45 * arrive) * (1 + leave * 1.8);
            s.ScaleX = scale; s.ScaleY = scale;
            var op = Clamp01(p * 1.6) * (1 - leave);
            _mark.FrameElements[i].Opacity = op;
            _mark.GlowElements[i].Opacity = BrandMark.GlowOpacity * op;
        }
        if (_mark.CoreElement is { } core)
        {
            var c = EaseOutBack(Clamp01((intro - 0.35) / 0.5));
            var k = Math.Max(0, c) * (1 + EaseInCubic(Clamp01(exit / 0.6)) * 4);
            ((ScaleTransform)core.RenderTransform).ScaleX = k; ((ScaleTransform)core.RenderTransform).ScaleY = k;
            core.Opacity = Clamp01(c) * (1 - Clamp01(exit / 0.7));
        }
        var w = EaseOutCubic(Clamp01((intro - 0.45) / 0.45)) * (1 - Clamp01(exit * 2.2));
        _words.Opacity = w;
        ((TranslateTransform)_name.RenderTransform).Y = (1 - w) * 14;
        var open = EaseInCubic(Clamp01(exit / 0.9));
        for (var i = 0; i < _clouds.Length; i++)
        {
            var (shape, move, x, y) = _clouds[i];
            var drift = 1 + (1 - EaseOutCubic(Clamp01(intro))) * 0.35 + open * 1.2;
            move.X = x * drift; move.Y = y * drift;
            shape.Opacity = (0.22 + 0.12 * EaseOutCubic(Clamp01(intro))) * (1 - open);
        }
        _paper.Opacity = 1 - EaseOutCubic(Clamp01((exit - 0.3) / 0.7));
        IsHitTestVisible = exit < 0.3;
    }

    private Task Animate(DependencyProperty property, int ms)
    {
        var done = new TaskCompletionSource();
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.HoldEnd };
        anim.Completed += (_, _) => done.TrySetResult();
        BeginAnimation(property, anim);
        return done.Task;
    }

    public Task PlayIntroAsync() => Animate(IntroProperty, 1150);

    private static readonly TaskCompletionSource IntroDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>
    /// Completes when the mark has finished weaving (or at once when there is no opening). The start-up work (diagnostic,
    /// live measures, process list) waits for it: during the intro the UI thread draws the opening and nothing else,
    /// so it stays fluid even on a modest PC.
    /// </summary>
    public static Task IntroFinished => IntroDone.Task;
    public static void MarkIntroFinished() => IntroDone.TrySetResult();
    public Task PlayExitAsync() => Animate(ExitProperty, 800);
}
