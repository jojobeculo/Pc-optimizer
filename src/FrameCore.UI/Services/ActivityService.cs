using System.Diagnostics;
using System.Runtime.InteropServices;
using FrameCore.BenchmarkManager.Detective;
using FrameCore.Core;

namespace FrameCore.UI.Services;

/// <summary>One running process at the last sample (what the Command centre's process list shows).</summary>
public sealed class ProcInfo
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    /// <summary>Program's own name from its file ("Google Chrome", "Discord"), else the process name.</summary>
    public string Title { get; init; } = "";
    public string? Company { get; init; }
    public bool HasWindow { get; init; }
    public int SessionId { get; init; }
    public double CpuPercent { get; init; }
    public long MemoryBytes { get; init; }
    public double IoBytesPerSec { get; init; }
    public long IoTotalBytes { get; init; }
    public double GpuPercent { get; init; }
    public long VramBytes { get; init; }
    /// <summary>Processor time used since the process started.</summary>
    public TimeSpan CpuTime { get; init; }
    public DateTime StartedLocal { get; init; }
    public bool IsSystem => SessionId == 0 || Pid <= 4;
}

/// <summary>
/// Every running program, every 2 seconds, from the kernel's process list (one call, no administrator rights): processor,
/// memory, disk/IO, graphics card, and the totals since each program started. Also tells which ones have a window
/// (the "apps" of Task Manager). Feeds the Command centre and the "now playing" detection.
/// </summary>
public sealed class ActivityService : IDisposable
{
    private readonly MonitoringService _monitoring;
    private Timer? _timer;
    private Dictionary<int, ProcessDetail> _previous = new();
    private long _previousTicks;
    private readonly Dictionary<int, (long Create, string? Path)> _paths = new();
    private readonly Dictionary<string, (string? Title, string? Company)> _files = new(StringComparer.OrdinalIgnoreCase);
    private int _busy;

    public IReadOnlyList<ProcInfo> Processes { get; private set; } = [];
    public DateTime SampledAt { get; private set; }
    public event EventHandler? Updated;

    public ActivityService(MonitoringService monitoring) => _monitoring = monitoring;

    public void Start()
    {
        if (_timer != null || !OperatingSystem.IsWindows()) return;
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(2));
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var now = Stopwatch.GetTimestamp();
            var snap = ProcessSampler.SnapshotDetails();
            if (snap.Count == 0) return;
            var seconds = _previousTicks == 0 ? 0 : (now - _previousTicks) / (double)Stopwatch.Frequency;
            var windows = WindowPids();
            var gpu = _monitoring.ProcessGpu;
            var vram = _monitoring.ProcessVram;
            var cpus = Math.Max(1, Environment.ProcessorCount);
            var list = new List<ProcInfo>(snap.Count);
            foreach (var p in snap)
            {
                if (p.Pid == 0) continue;
                var before = _previous.TryGetValue(p.Pid, out var b) && b.CreateTimeUtcTicks == p.CreateTimeUtcTicks ? b : null;
                var cpu = seconds > 0 && before != null ? Math.Max(0, (p.CpuTime100ns - before.CpuTime100ns) / 1e7 / seconds / cpus * 100) : 0;
                var io = p.ReadBytes + p.WriteBytes + p.OtherBytes;
                var ioBefore = before == null ? io : before.ReadBytes + before.WriteBytes + before.OtherBytes;
                var path = PathOf(p);
                var (title, company) = path == null ? (null, null) : FileInfoOf(path);
                list.Add(new ProcInfo
                {
                    Pid = p.Pid, Name = p.Name, Path = path, Company = company, SessionId = p.SessionId,
                    Title = !string.IsNullOrWhiteSpace(title) ? title! : System.IO.Path.GetFileNameWithoutExtension(p.Name),
                    HasWindow = windows.Contains(p.Pid),
                    CpuPercent = Math.Min(100, cpu),
                    MemoryBytes = p.PrivateWorkingSet > 0 ? p.PrivateWorkingSet : p.WorkingSet,
                    IoBytesPerSec = seconds > 0 ? Math.Max(0, (io - ioBefore) / seconds) : 0,
                    IoTotalBytes = io,
                    GpuPercent = gpu.TryGetValue(p.Pid, out var g) ? g : 0,
                    VramBytes = vram.TryGetValue(p.Pid, out var v) ? v : 0,
                    CpuTime = TimeSpan.FromTicks(p.CpuTime100ns),
                    StartedLocal = p.CreateTimeUtcTicks > 0 ? new DateTime(p.CreateTimeUtcTicks, DateTimeKind.Utc).ToLocalTime() : DateTime.MinValue,
                });
            }
            _previous = snap.Where(p => p.Pid != 0).GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First());
            _previousTicks = now;
            foreach (var gone in _paths.Keys.Where(k => !_previous.ContainsKey(k)).ToList()) _paths.Remove(gone);
            Processes = list;
            SampledAt = DateTime.Now;
            Updated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Log.Warn("Activity", ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private string? PathOf(ProcessDetail p)
    {
        if (p.Pid <= 4) return null;
        if (_paths.TryGetValue(p.Pid, out var c) && c.Create == p.CreateTimeUtcTicks) return c.Path;
        var path = ProcessClassifier.ImagePath(p.Pid);
        _paths[p.Pid] = (p.CreateTimeUtcTicks, path);
        return path;
    }

    private (string? Title, string? Company) FileInfoOf(string path)
    {
        if (_files.TryGetValue(path, out var f)) return f;
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(path);
            var title = vi.FileDescription?.Trim();
            // Some programs describe themselves with a sentence or nothing useful: keep short, real names only.
            if (string.IsNullOrWhiteSpace(title) || title.Length > 48) title = vi.ProductName?.Trim();
            if (title is { Length: > 48 }) title = null;
            f = (title, vi.CompanyName?.Trim());
        }
        catch { f = (null, null); }
        _files[path] = f;
        return f;
    }

    // ------------------------------------------------------------------ visible top-level windows → their processes
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);

    public static HashSet<int> WindowPids()
    {
        var pids = new HashSet<int>();
        if (!OperatingSystem.IsWindows()) return pids;
        try
        {
            EnumWindows((h, _) =>
            {
                const int GWL_EXSTYLE = -20; const int WS_EX_TOOLWINDOW = 0x80; const uint GW_OWNER = 4;
                if (IsWindowVisible(h) && GetWindowTextLengthW(h) > 0 && GetWindow(h, GW_OWNER) == IntPtr.Zero
                    && (GetWindowLongW(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0)
                {
                    GetWindowThreadProcessId(h, out var pid);
                    pids.Add(pid);
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex) { Log.Warn("Activity", "windows: " + ex.Message); }
        return pids;
    }

    public void Dispose() => _timer?.Dispose();
}
