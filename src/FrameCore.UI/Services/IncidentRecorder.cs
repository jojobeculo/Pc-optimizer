using System.Diagnostics;
using FrameCore.Core;

namespace FrameCore.UI.Services;

/// <summary>A slowdown seen by FrameCore itself while it was running (RAM full, overheating, video memory full).</summary>
public sealed class Incident
{
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>ramFull | cpuHot | gpuHot | vramFull</summary>
    public string Kind { get; set; } = "";
    /// <summary>Program in the foreground / using the most memory at that moment (when known).</summary>
    public string? Process { get; set; }
    public double? Value { get; set; }
    public int Seconds { get; set; }
}

/// <summary>
/// Watches the one-second monitoring loop and writes down the moments when the PC struggles (2.3): memory full with
/// Windows reading pages back from the disk (the freezes of a city builder), a processor or graphics card at critical
/// temperature, a full video memory. Only while FrameCore runs; kept in %LOCALAPPDATA%\FrameCore\Incidents.json.
/// </summary>
public sealed class IncidentRecorder : IDisposable
{
    private readonly MonitoringService _monitoring;
    private readonly Dictionary<string, int> _streak = new();
    private readonly Dictionary<string, DateTime> _last = new();
    private readonly object _gate = new();
    private static string FilePath => Path.Combine(AppPaths.Root, "Incidents.json");
    private const int Keep = 300;

    public IncidentRecorder(MonitoringService monitoring)
    {
        _monitoring = monitoring;
        _monitoring.Updated += OnSample;
    }

    public event EventHandler<Incident>? Recorded;

    private void OnSample(object? sender, MonitorSnapshot s)
    {
        var ramFull = s.Memory.UsedPercent >= 95 && (s.Memory.HardFaultsPerSec ?? 0) >= 300;
        Track("ramFull", ramFull, 5, s.Memory.UsedPercent, true);
        Track("cpuHot", s.CpuTemp is >= 95, 5, s.CpuTemp, false);
        Track("gpuHot", s.GpuTemp is >= 88, 5, s.GpuTemp, false);
        var g = s.PrimaryGpu;
        var vramFull = g?.DedicatedUsedBytes is { } used && g.DedicatedTotalBytes is { } total and > 0 && used >= 0.97 * total;
        Track("vramFull", vramFull, 10, g?.DedicatedUsedBytes is { } u ? u / 1073741824.0 : null, false);
    }

    private void Track(string kind, bool active, int seconds, double? value, bool topMemoryProcess)
    {
        lock (_gate)
        {
            if (!active) { _streak[kind] = 0; return; }
            var n = _streak.GetValueOrDefault(kind) + 1;
            _streak[kind] = n;
            if (n != seconds) return;
            // One entry per kind every 10 minutes at most: a long episode is one problem, not hundreds.
            if (_last.TryGetValue(kind, out var t) && DateTime.Now - t < TimeSpan.FromMinutes(10)) return;
            _last[kind] = DateTime.Now;
        }
        var incident = new Incident { Kind = kind, Value = value is { } v ? Math.Round(v, 1) : null, Seconds = seconds, Process = topMemoryProcess ? TopMemoryProcess() : ForegroundName() };
        Task.Run(() =>
        {
            try
            {
                lock (_gate)
                {
                    var list = Load();
                    list.Add(incident);
                    if (list.Count > Keep) list.RemoveRange(0, list.Count - Keep);
                    Json.WriteAtomic(FilePath, list);
                }
                Recorded?.Invoke(this, incident);
            }
            catch (Exception ex) { Log.Warn("Incidents", ex.Message); }
        });
    }

    public static List<Incident> Load()
    {
        try { return File.Exists(FilePath) ? Json.Read<List<Incident>>(FilePath) ?? new() : new(); }
        catch (Exception ex) { Log.Warn("Incidents", "unreadable: " + ex.Message); return new(); }
    }

    private static string? TopMemoryProcess()
    {
        try
        {
            var top = Process.GetProcesses().Select(p => { try { return (p.ProcessName, p.WorkingSet64); } catch { return (p.ProcessName, 0L); } })
                .GroupBy(x => x.ProcessName).Select(gr => (name: gr.Key, bytes: gr.Sum(x => x.Item2))).OrderByDescending(x => x.bytes).FirstOrDefault();
            return top.name == null ? null : $"{top.name} ({top.bytes / 1073741824.0:0.0} Go)";
        }
        catch { return null; }
    }

    private static string? ForegroundName()
    {
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            GetWindowThreadProcessId(h, out var pid);
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return null; }
    }

    public void Dispose() => _monitoring.Updated -= OnSample;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
