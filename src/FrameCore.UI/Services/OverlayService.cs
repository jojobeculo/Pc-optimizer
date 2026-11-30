using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using FrameCore.BenchmarkManager;
using FrameCore.Core;
using FrameCore.Core.Localization;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.ViewModels;

namespace FrameCore.UI.Services;

/// <summary>One value the overlay can show. Group "simple" values are suggested first; "advanced" ones are for curious users.</summary>
public sealed record OverlayItemDef(string Key, string Group, string Component);

/// <summary>
/// Drives the performance overlay (2.3): which values, computed from the one-second monitoring loop, plus a live frame
/// counter for the game in the foreground (ETW present events through the elevated worker). Toggled from Settings or
/// with Ctrl + Alt + O from anywhere.
/// </summary>
public sealed class OverlayService : IDisposable
{
    public static readonly OverlayItemDef[] Catalog =
    {
        new("fps", "simple", "Gpu"), new("fpsLow", "simple", "Gpu"), new("cpuLoad", "simple", "Cpu"), new("cpuTemp", "simple", "Cpu"),
        new("gpuLoad", "simple", "Gpu"), new("gpuTemp", "simple", "Gpu"), new("ramUsed", "simple", "Memory"), new("vramUsed", "simple", "Gpu"),
        new("clock", "simple", "System"),
        new("frametime", "advanced", "Gpu"), new("cpuClock", "advanced", "Cpu"), new("cpuPower", "advanced", "Cpu"), new("cpuMaxCore", "advanced", "Cpu"),
        new("cpuLimit", "advanced", "Cpu"), new("gpuHotspot", "advanced", "Gpu"), new("gpuClock", "advanced", "Gpu"), new("gpuMemClock", "advanced", "Gpu"),
        new("gpuPower", "advanced", "Gpu"), new("gpuFan", "advanced", "Gpu"), new("gpuLimit", "advanced", "Gpu"), new("commit", "advanced", "Memory"),
        new("hardFaults", "advanced", "Memory"), new("fans", "advanced", "System"), new("ssdTemp", "advanced", "Storage"),
    };

    private static readonly HashSet<string> FpsKeys = new() { "fps", "fpsLow", "frametime" };
    private readonly ShellViewModel _shell;
    private OverlayWindow? _window;
    private HwndSource? _source;
    private IntPtr _hwnd;
    private const int HotkeyId = 0x4643;
    private CancellationTokenSource? _fpsCts;
    private readonly object _fpsGate = new();
    private readonly List<(DateTime t, double ms)> _frames = new();
    private string? _fpsState = "noGame";

    public OverlayService(ShellViewModel shell) => _shell = shell;

    private OverlaySettings S => _shell.Services.Settings.Overlay;
    public bool IsShown => _window != null;

    /// <summary>Raised when the overlay is switched on or off outside the settings page (keyboard shortcut).</summary>
    public event EventHandler? Toggled;

    /// <summary>Opens, reconfigures or closes the overlay to match the settings.</summary>
    public void Apply()
    {
        if (Dialogs.Headless && !_forceForTour) return;
        if (!S.Enabled) { Close(); return; }
        if (_window == null)
        {
            _window = new OverlayWindow();
            _window.Show();
            _shell.Monitoring.Updated += OnSample;
        }
        _window.Configure(S, Items().Select(d => (d.Key, Loc.T("overlay.item." + d.Key + ".short"))).ToList());
        if (S.Items.Any(FpsKeys.Contains)) StartFps(); else StopFps();
        if (_shell.Monitoring.Last is { } last) OnSample(this, last);
    }

    private bool _forceForTour;

    /// <summary>Automated tour: shows the overlay with every value for a few seconds and saves a picture of it.</summary>
    public async Task CaptureForTourAsync(string path)
    {
        var saved = (S.Enabled, S.Items.ToList(), S.Layout);
        try
        {
            _forceForTour = true;
            S.Enabled = true;
            S.Items = Catalog.Select(c => c.Key).ToList();
            Apply();
            await Task.Delay(3500);
            _window?.SaveImage(path);
        }
        finally
        {
            (S.Enabled, S.Items, S.Layout) = saved;
            Close();
            _forceForTour = false;
        }
    }

    public void Toggle()
    {
        S.Enabled = !S.Enabled;
        _shell.Services.Settings.Save();
        Apply();
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    private IEnumerable<OverlayItemDef> Items() => S.Items.Select(k => Catalog.FirstOrDefault(c => c.Key == k)).Where(d => d != null).Cast<OverlayItemDef>();

    private void Close()
    {
        StopFps();
        _shell.Monitoring.Updated -= OnSample;
        _window?.Close();
        _window = null;
    }

    // ------------------------------------------------------------------ values
    private static string N(double? v, string format, string unit) =>
        v is { } x && !double.IsNaN(x) ? x.ToString(format, CultureInfo.CurrentCulture) + unit : "—";

    private void OnSample(object? sender, MonitorSnapshot s) => ShellViewModel.Ui(() =>
    {
        if (_window == null) return;
        var cells = new List<OverlayCell>();
        var heat = S.HeatAlerts;
        var g = s.PrimaryGpu;
        double fps, low, ft;
        string? fpsState;
        lock (_fpsGate) (fps, low, ft, fpsState) = FpsNow();
        foreach (var d in Items())
        {
            var (dot, _) = Palette.For(d.Component);
            Brush? color = null;
            string value;
            switch (d.Key)
            {
                case "fps": value = fpsState != null ? Loc.T("overlay.fps." + fpsState) : N(fps, "0", ""); break;
                case "fpsLow": value = fpsState != null ? "—" : N(low, "0", ""); break;
                case "frametime": value = fpsState != null ? "—" : N(ft, "0.0", " ms"); break;
                case "cpuLoad": value = N(s.Cpu.TotalPercent, "0", " %"); break;
                case "cpuTemp": value = N(s.CpuTemp, "0", " °C"); if (heat && s.CpuTemp is { } ct) color = TempScale.BrushAt(ct); break;
                case "cpuClock": value = s.Cpu.EffectiveMhz is { } mhz ? (mhz / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " GHz" : "—"; break;
                case "cpuPower": value = N(s.CpuPowerW, "0", " W"); break;
                case "cpuMaxCore": value = N(s.Cpu.PerCore.Count > 0 ? s.Cpu.MaxCorePercent : null, "0", " %"); break;
                case "cpuLimit": value = N(s.Cpu.PerformanceLimitPercent, "0", " %"); break;
                case "gpuLoad": value = N(g?.UtilizationPercent, "0", " %"); break;
                case "gpuTemp": value = N(s.GpuTemp, "0", " °C"); if (heat && s.GpuTemp is { } gt) color = TempScale.BrushAt(gt); break;
                case "gpuHotspot": value = N(s.GpuHotspot, "0", " °C"); if (heat && s.GpuHotspot is { } gh) color = TempScale.BrushAt(gh - 10); break;
                case "gpuClock": value = N(g?.CoreClockMhz, "0", " MHz"); break;
                case "gpuMemClock": value = N(g?.MemoryClockMhz, "0", " MHz"); break;
                case "gpuPower": value = g?.PowerW is { } pw ? pw.ToString("0", CultureInfo.CurrentCulture) + (g.PowerLimitW is { } pl and > 0 ? " / " + pl.ToString("0", CultureInfo.CurrentCulture) : "") + " W" : "—"; break;
                case "gpuFan": value = N(g?.FanPercent, "0", " %"); break;
                case "gpuLimit": value = g?.LimitReasons.FirstOrDefault() is { } reason ? (reason.Length > 26 ? reason[..26] + "…" : reason) : Loc.T("overlay.none"); break;
                case "ramUsed":
                    value = s.Memory.TotalBytes > 0
                        ? (s.Memory.UsedBytes / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + " / " + (s.Memory.TotalBytes / 1073741824.0).ToString("0", CultureInfo.CurrentCulture) + " Go"
                        : "—";
                    if (heat && s.Memory.UsedPercent >= 92) color = TempScale.BrushAt(91);
                    break;
                case "vramUsed":
                    value = g?.DedicatedUsedBytes is { } vu
                        ? (vu / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + (g.DedicatedTotalBytes is { } vt and > 0 ? " / " + (vt / 1073741824.0).ToString("0", CultureInfo.CurrentCulture) : "") + " Go"
                        : "—";
                    if (heat && g?.DedicatedUsedBytes is { } u2 && g.DedicatedTotalBytes is { } t2 and > 0 && u2 >= 0.95 * t2) color = TempScale.BrushAt(91);
                    break;
                case "commit":
                    value = s.Memory.CommitLimitBytes > 0
                        ? (s.Memory.CommitBytes / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + " / " + (s.Memory.CommitLimitBytes / 1073741824.0).ToString("0", CultureInfo.CurrentCulture) + " Go"
                        : "—";
                    break;
                case "hardFaults": value = N(s.Memory.HardFaultsPerSec, "0", " /s"); break;
                case "fans":
                {
                    var fans = s.Sensors?.Readings.Where(r => r.Type == "Fan" && r.Value is > 50).Select(r => r.Value!.Value).Take(3).ToList();
                    value = fans is { Count: > 0 } ? string.Join(" · ", fans.Select(f => f.ToString("0", CultureInfo.CurrentCulture))) + " " + Loc.T("overlay.rpm") : "—";
                    break;
                }
                case "ssdTemp":
                {
                    var t = s.Sensors?.Readings.FirstOrDefault(r => r.HardwareType == "Storage" && r.Type == "Temperature" && r.Value != null)?.Value;
                    value = N(t, "0", " °C");
                    if (heat && t is { } st) color = TempScale.BrushAt(st + 15);
                    break;
                }
                case "clock": value = DateTime.Now.ToString("t", CultureInfo.CurrentCulture); break;
                default: value = "—"; break;
            }
            cells.Add(new OverlayCell(d.Key, "", value, color, dot));
        }
        string? alert = null;
        if (heat)
        {
            if (TempScale.Level(s.CpuTemp ?? double.NaN, gpu: false) is "hot" or "critical") alert = Loc.T("overlay.alert.cpu", N(s.CpuTemp, "0", " °C"));
            else if (TempScale.Level(s.GpuTemp ?? double.NaN, gpu: true) is "hot" or "critical") alert = Loc.T("overlay.alert.gpu", N(s.GpuTemp, "0", " °C"));
        }
        _window.Update(cells, alert);
    });

    // ------------------------------------------------------------------ live frame rate
    private (double fps, double low, double ft, string? state) FpsNow()
    {
        if (_fpsState != null) return (double.NaN, double.NaN, double.NaN, _fpsState);
        var cut = DateTime.UtcNow.AddSeconds(-2);
        var recent = _frames.Where(f => f.t >= cut).Select(f => f.ms).ToList();
        if (recent.Count == 0) return (double.NaN, double.NaN, double.NaN, "noFrames");
        var avg = recent.Average();
        var all = _frames.Select(f => f.ms).OrderByDescending(x => x).ToList();
        // 1 % low over the last 10 s: frame rate of the slowest 1 % of frames.
        var worst = all.Take(Math.Max(1, all.Count / 100)).Average();
        return (1000 / avg, 1000 / worst, avg, null);
    }

    private void StartFps()
    {
        if (_fpsCts != null) return;
        _fpsCts = new CancellationTokenSource();
        var ct = _fpsCts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var pid = ForegroundProcessId();
                    if (pid == 0 || pid == Environment.ProcessId || IsShell(pid)) SetState("noGame");
                    else if (!_shell.Privileged.IsConnected) SetState("admin");
                    else
                    {
                        var r = _shell.Privileged.LiveFps(pid);
                        if (r.Error == "admin") SetState("admin");
                        else if (r.Error != null) SetState("noFrames");
                        else
                        {
                            lock (_fpsGate)
                            {
                                var now = DateTime.UtcNow;
                                foreach (var ms in r.FrameTimesMs) if (ms is > 0 and < 2000) _frames.Add((now, ms));
                                _frames.RemoveAll(f => f.t < now.AddSeconds(-10));
                                _fpsState = _frames.Count > 0 ? null : "noFrames";
                            }
                        }
                    }
                    await Task.Delay(1000, ct);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Log.Warn("Overlay", "fps: " + ex.Message);
                    SetState("noFrames");
                    try { await Task.Delay(3000, ct); } catch { break; }
                }
            }
        }, ct);
    }

    private void SetState(string state)
    {
        lock (_fpsGate) { _fpsState = state; _frames.Clear(); }
    }

    private void StopFps()
    {
        _fpsCts?.Cancel();
        _fpsCts = null;
        SetState("noGame");
    }

    private static readonly HashSet<string> ShellNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp", "TextInputHost", "ApplicationFrameHost",
    };

    private static bool IsShell(int pid)
    {
        try { return ShellNames.Contains(System.Diagnostics.Process.GetProcessById(pid).ProcessName); }
        catch { return true; }
    }

    private static int ForegroundProcessId()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(h, out var pid);
        return (int)pid;
    }

    // ------------------------------------------------------------------ keyboard shortcut (Ctrl + Alt + O)
    public void AttachHotkey(Window main)
    {
        try
        {
            _hwnd = new WindowInteropHelper(main).Handle;
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
            if (!RegisterHotKey(_hwnd, HotkeyId, ModControl | ModAlt | ModNoRepeat, 0x4F)) Log.Warn("Overlay", "Ctrl+Alt+O already used by another program");
        }
        catch (Exception ex) { Log.Warn("Overlay", "hotkey: " + ex.Message); }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId) { Toggle(); handled = true; }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        try
        {
            Close();
            if (_hwnd != IntPtr.Zero) UnregisterHotKey(_hwnd, HotkeyId);
            _source?.RemoveHook(WndProc);
        }
        catch { /* shutting down */ }
    }

    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000;
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
