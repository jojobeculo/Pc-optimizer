using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FrameCore.UI;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea();
        // Frosted top bar: a blurred snapshot of the page part under it, refreshed only when something moves under it.
        _frostTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher) { Interval = TimeSpan.FromMilliseconds(40) };
        _frostTimer.Tick += (_, _) => { _frostTimer.Stop(); RenderFrost(); };
        Frost.SizeChanged += (_, _) => RefreshFrost();
        Loaded += (_, _) => RefreshFrost(800);
        if (FrameCore.UI.Infrastructure.Motion.Enabled) StartSplash();
        else FrameCore.UI.Infrastructure.SplashOverlay.MarkIntroFinished();
        PageSurface.AddHandler(System.Windows.Controls.ScrollViewer.ScrollChangedEvent, new System.Windows.Controls.ScrollChangedEventHandler((_, _) => RefreshFrost()));
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is System.ComponentModel.INotifyPropertyChanged vm)
                vm.PropertyChanged += (_, a) =>
                {
                    // New page: once it has appeared, and again after its entrance animation.
                    if (a.PropertyName is "CurrentPage" or "CurrentKey") { RefreshFrost(250); RefreshFrost(700); }
                };
        };
        SourceInitialized += (_, _) => ApplyTitleBarTheme(((App)Application.Current).Resources["Brush.Bg0"] is System.Windows.Media.SolidColorBrush b && b.Color.R < 128);
    }

    /// <summary>
    /// Opening: the mark weaves itself, then flies apart to reveal the app (about 2 s, never blocks it). It starts from the
    /// first frame actually on screen (ContentRendered), so no part of it is played before the window is visible.
    /// </summary>
    private void StartSplash()
    {
        var splash = new FrameCore.UI.Infrastructure.SplashOverlay();
        SplashHost.Children.Add(splash);
        _underSplash = ((System.Windows.Controls.Panel)SplashHost.Parent).Children.OfType<UIElement>()
            .Where(c => c != SplashHost && c.Visibility == Visibility.Visible).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var started = false;
        async void Play()
        {
            if (started) return;
            started = true;
            try
            {
                FrameCore.Core.Log.Info("Splash", $"window on screen after {clock.ElapsedMilliseconds} ms, opening starts");
                // The opening covers the whole window, but WPF still redraws what lies under it wherever something moves
                // (it does not skip hidden content): the sidebar and the page are set aside until the opening lifts.
                foreach (var c in _underSplash) c.Visibility = Visibility.Hidden;
                await Task.Delay(60);
                // Frames actually drawn while it plays: the fluidity the user sees, measured (not guessed).
                var frames = 0;
                void Count(object? s, EventArgs e) => frames++;
                System.Windows.Media.CompositionTarget.Rendering += Count;
                var played = System.Diagnostics.Stopwatch.StartNew();
                await splash.PlayIntroAsync();
                FrameCore.UI.Infrastructure.SplashOverlay.MarkIntroFinished();
                await Task.Delay(260);   // the woven mark holds a moment
                foreach (var c in _underSplash) c.Visibility = Visibility.Visible;
                await splash.PlayExitAsync();
                System.Windows.Media.CompositionTarget.Rendering -= Count;
                var fps = frames / Math.Max(0.001, played.Elapsed.TotalSeconds);
                FrameCore.Core.Log.Info("Splash", $"opening played in full ({clock.ElapsedMilliseconds} ms): {frames} frames in {played.ElapsedMilliseconds} ms, {fps:0} fps, render tier {System.Windows.Media.RenderCapability.Tier >> 16}");
            }
            catch (Exception ex) { FrameCore.Core.Log.Warn("Splash", ex.Message); }
            finally
            {
                FrameCore.UI.Infrastructure.SplashOverlay.MarkIntroFinished();
                foreach (var c in _underSplash) c.Visibility = Visibility.Visible;
                SplashHost.Children.Remove(splash);
                _splashActive = false;
                RefreshFrost();
                // The page under the opening appears now: its rings, counters and curves fill in front of the user.
                FrameCore.UI.Infrastructure.MotionReplay.Replay(PageSurface);
            }
        }
        ContentRendered += (_, _) => Play();
        // Safety net: if ContentRendered never comes (unusual window states), the opening still plays and gets out of the way.
        Loaded += async (_, _) => { await Task.Delay(1500); Play(); };
        SplashPlaying = true;
        _splashActive = true;
    }

    /// <summary>While the opening covers the window the frosted bar is not redrawn (invisible, and costly on the UI thread).</summary>
    private bool _splashActive;
    private List<UIElement> _underSplash = new();

    /// <summary>True when the opening was started for this window (reported by the launch check).</summary>
    public bool SplashPlaying { get; private set; }

    /// <summary>For the automated tour: shows one exact moment of the opening animation.</summary>
    public FrameCore.UI.Infrastructure.SplashOverlay ShowSplashFrame(double intro, double exit)
    {
        var splash = new FrameCore.UI.Infrastructure.SplashOverlay { Intro = intro, Exit = exit };
        SplashHost.Children.Add(splash);
        return splash;
    }

    public void HideSplash(FrameCore.UI.Infrastructure.SplashOverlay splash) => SplashHost.Children.Remove(splash);

    private readonly DispatcherTimer _frostTimer;
    private WriteableBitmap? _frost;
    private byte[]? _frostPixels;

    /// <summary>Asks for a new frosted snapshot (coalesced: at most one every 40 ms while scrolling).</summary>
    public void RefreshFrost(int delayMs = 0)
    {
        if (_splashActive) return;
        if (delayMs > 0)
        {
            var once = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(delayMs) };
            once.Tick += (_, _) => { once.Stop(); RefreshFrost(); };
            once.Start();
            return;
        }
        if (!_frostTimer.IsEnabled) _frostTimer.Start();
    }

    /// <summary>
    /// Draws the page region under the top bar at half resolution, blurs it once, and shows the result as a plain bitmap:
    /// nothing is recomputed per frame, so the effect costs nothing while the app sits idle.
    /// </summary>
    private void RenderFrost()
    {
        try
        {
            double w = Frost.ActualWidth, h = Frost.ActualHeight;
            if (w < 4 || h < 4 || PageSurface.ActualWidth < 4) return;
            const double scale = 0.5;
            const int pad = 24;            // half-resolution pixels around the region, cropped away after the blur
            const double radius = 20;
            int pw = (int)Math.Ceiling(w * scale), ph = (int)Math.Ceiling(h * scale);
            int cw = pw + 2 * pad, ch = ph + 2 * pad;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var p = pad / scale;
                var page = new VisualBrush(PageSurface) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(-p, -p, w + 2 * p, h + 2 * p), Stretch = Stretch.Fill };
                // Opaque base first: the blur then has real colour all around and never fades at the edges.
                dc.DrawRectangle((Brush)FindResource("Brush.Bg0"), null, new Rect(0, 0, cw, ch));
                dc.DrawRectangle(page, null, new Rect(0, 0, cw, ch));
            }
            var sharp = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
            sharp.Render(dv);
            sharp.Freeze();
            var blurred = new System.Windows.Controls.Image { Source = sharp, Width = cw, Height = ch, Stretch = Stretch.Fill, Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian } };
            blurred.Measure(new Size(cw, ch));
            blurred.Arrange(new Rect(0, 0, cw, ch));
            var result = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
            result.Render(blurred);
            // Copy into one reusable bitmap: the two render targets above are released at once instead of piling up.
            if (_frost == null || _frost.PixelWidth != pw || _frost.PixelHeight != ph)
            {
                _frost = new WriteableBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32, null);
                _frostPixels = new byte[pw * ph * 4];
                FrostBrush.ImageSource = _frost;
            }
            result.CopyPixels(new Int32Rect(pad, pad, pw, ph), _frostPixels!, pw * 4, 0);
            _frost.WritePixels(new Int32Rect(0, 0, pw, ph), _frostPixels!, pw * 4, 0);
        }
        catch (Exception ex) { FrameCore.Core.Log.Warn("Frost", ex.Message); }
    }

    /// <summary>Never open larger than the screen (1366×768 laptops, 125–150 % scaling): shrink and center.</summary>
    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width - 16);
        Height = Math.Min(Height, area.Height - 16);
        if (area.Width < 1200 || area.Height < 760) WindowState = WindowState.Maximized;
    }

    /// <summary>Dark/light native title bar (DWMWA_USE_IMMERSIVE_DARK_MODE = 20, Windows 11).</summary>
    public void ApplyTitleBarTheme(bool dark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var value = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int));
        }
        catch { /* older Windows builds: keep default title bar */ }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
