using System.Diagnostics;
using FrameCore.Core;
using FrameCore.Core.Monitoring;
using FrameCore.Core.Platform;
using FrameCore.CpuManager;
using FrameCore.GpuManager;
using FrameCore.MemoryManager;

namespace FrameCore.UI.Services;

/// <summary>
/// Optional background recorder ("Record since switch-on"): started with Windows (current user, no administrator
/// rights, no window), it notes processor, graphics card, memory, disk and network use every 2 seconds and keeps one
/// 10-second average on disk, so the Command centre can show the whole session even if FrameCore was opened later.
/// Lowest priority; a few MB on disk per day; the files of the last 7 days are kept.
/// </summary>
public static class HistoryRecorder
{
    private const string RunKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "FrameCore.Recorder";
    private const string MutexName = @"Local\FrameCore.Recorder";
    private const string StopEventName = @"Local\FrameCore.Recorder.Stop";

    private static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FrameCore.exe");

    public static bool IsRunning()
    {
        try { using var m = Mutex.OpenExisting(MutexName); return true; } catch { return false; }
    }

    /// <summary>Turns the recorder on (starts with Windows and now) or off (removed from start-up and stopped).</summary>
    public static void SetEnabled(IRegistryAccess reg, bool on)
    {
        try
        {
            if (on)
            {
                reg.SetValue(RunKey, RunValue, "String", $"\"{Exe}\" --record");
                EnsureRunning();
            }
            else
            {
                if (reg.GetValue(RunKey, RunValue) != null) reg.DeleteValue(RunKey, RunValue);
                try { using var e = EventWaitHandle.OpenExisting(StopEventName); e.Set(); } catch { }
            }
        }
        catch (Exception ex) { Log.Warn("Recorder", ex.Message); }
    }

    /// <summary>Asks a running recorder to stop and waits until it has (installer, uninstaller).</summary>
    public static int StopAndWait()
    {
        try { using var e = EventWaitHandle.OpenExisting(StopEventName); e.Set(); } catch { return 0; }
        for (var i = 0; i < 50 && IsRunning(); i++) Thread.Sleep(100);
        return IsRunning() ? 1 : 0;
    }

    public static void EnsureRunning()
    {
        if (IsRunning()) return;
        try { Process.Start(new ProcessStartInfo(Exe, "--record") { UseShellExecute = false, CreateNoWindow = true }); }
        catch (Exception ex) { Log.Warn("Recorder", "start: " + ex.Message); }
    }

    /// <summary>The recorder process itself (FrameCore.exe --record).</summary>
    public static int Run()
    {
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first) return 0;
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
        try { using var self = Process.GetCurrentProcess(); self.PriorityClass = ProcessPriorityClass.Idle; } catch { }
        Directory.CreateDirectory(HistoryFile.Directory);
        HistoryFile.Prune();
        var file = Path.Combine(HistoryFile.Directory, BootClock.FileName(BootClock.BootUtc));
        Log.Info("Recorder", "recording to " + file);
        using var cpu = new CpuMonitor();
        using var mem = new MemoryMonitor();
        using var pdh = new PdhQuery();
        pdh.Add("gpu", @"\GPU Engine(*)\Utilization Percentage");
        pdh.Add("vram", @"\GPU Adapter Memory(*)\Dedicated Usage");
        pdh.Add("diskIdle", @"\PhysicalDisk(_Total)\% Idle Time");
        pdh.Add("netDown", @"\Network Interface(*)\Bytes Received/sec");
        pdh.Add("netUp", @"\Network Interface(*)\Bytes Sent/sec");
        pdh.Collect();
        var sum = new double[HistoryStore.Metrics];
        var n = new int[HistoryStore.Metrics];
        long bucket = -1;
        while (!stop.WaitOne(TimeSpan.FromSeconds(2)))
        {
            try
            {
                var c = cpu.Read();
                var m = mem.Read();
                pdh.Collect();
                var engines = GpuMonitor.AggregateEngines(pdh.GetArray("gpu"));
                var gpu = engines.Values.Select(e => e.Values.DefaultIfEmpty(0).Max()).DefaultIfEmpty(double.NaN).Max();
                var values = new double[HistoryStore.Metrics];
                Array.Fill(values, double.NaN);
                values[(int)Metric.Cpu] = c.TotalPercent ?? double.NaN;
                values[(int)Metric.Gpu] = double.IsNaN(gpu) ? double.NaN : Math.Min(100, gpu);
                values[(int)Metric.Ram] = m.TotalBytes > 0 ? m.UsedPercent : double.NaN;
                values[(int)Metric.Disk] = pdh.Get("diskIdle") is { } idle ? Math.Clamp(100 - idle, 0, 100) : double.NaN;
                var down = pdh.GetArray("netDown"); var up = pdh.GetArray("netUp");
                values[(int)Metric.NetDown] = down.Count > 0 ? down.Values.Sum() : double.NaN;
                values[(int)Metric.NetUp] = up.Count > 0 ? up.Values.Sum() : double.NaN;
                values[(int)Metric.CpuClock] = c.EffectiveMhz ?? double.NaN;
                var b = HistoryStore.BucketOf(DateTime.UtcNow);
                if (bucket >= 0 && b != bucket)
                {
                    var point = new double[HistoryStore.Metrics];
                    for (var k = 0; k < point.Length; k++) { point[k] = n[k] > 0 ? sum[k] / n[k] : double.NaN; sum[k] = 0; n[k] = 0; }
                    HistoryFile.Append(file, bucket, point);
                }
                bucket = b;
                for (var k = 0; k < values.Length; k++) if (!double.IsNaN(values[k])) { sum[k] += values[k]; n[k]++; }
            }
            catch (Exception ex) { Log.Warn("Recorder", ex.Message); }
        }
        Log.Info("Recorder", "stopped");
        return 0;
    }
}
