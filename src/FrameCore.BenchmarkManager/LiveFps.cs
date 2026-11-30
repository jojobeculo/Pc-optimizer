using FrameCore.Core;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace FrameCore.BenchmarkManager;

public sealed class LiveFpsRequest
{
    public int ProcessId { get; set; }
}

public sealed class LiveFpsReading
{
    public int ProcessId { get; set; }
    /// <summary>Frame times (ms) presented by the process since the previous reading.</summary>
    public List<double> FrameTimesMs { get; set; } = new();
    /// <summary>null when the reading is valid; "admin" when the trace cannot be opened without administrator rights.</summary>
    public string? Error { get; set; }
}

/// <summary>
/// Live frame rate for the performance overlay (2.3): one persistent ETW session on the DXGI / D3D9 present events
/// (the same events as the in-game capture), started on the first reading and stopped 15 s after the last one.
/// Each reading returns the frame times of one process since the previous reading, so a reading every second costs
/// a few microseconds instead of opening a new trace every time. Requires administrator rights (elevated worker).
/// </summary>
public static class LiveFpsMeter
{
    private static readonly object Gate = new();
    private static TraceEventSession? _session;
    private static readonly Dictionary<int, List<double>> Stamps = new();
    private static DateTime _lastRead;
    private static Timer? _idle;
    private const int DxgiPresentStart = 42, DxgiPresentMpoStart = 55, D3D9PresentStart = 1;
    private const int MaxStampsPerProcess = 20000;

    public static LiveFpsReading Read(LiveFpsRequest request)
    {
        var reading = new LiveFpsReading { ProcessId = request.ProcessId };
        if (!AppInfo.IsElevated) { reading.Error = "admin"; return reading; }
        lock (Gate)
        {
            _lastRead = DateTime.UtcNow;
            try { if (_session == null) Start(); }
            catch (Exception ex)
            {
                Log.Warn("LiveFps", "ETW session failed: " + ex.Message);
                reading.Error = ex.Message;
                return reading;
            }
            if (Stamps.TryGetValue(request.ProcessId, out var list) && list.Count >= 2)
            {
                list.Sort();
                reading.FrameTimesMs = FrameStatistics.FromTimestamps(list);
                var last = list[^1];
                list.Clear();
                list.Add(last); // the next reading starts from the last frame seen
            }
            // Only the process being watched is kept.
            foreach (var pid in Stamps.Keys.Where(k => k != request.ProcessId).ToList()) Stamps.Remove(pid);
        }
        return reading;
    }

    private static void Start()
    {
        var session = new TraceEventSession("FrameCore-LiveFps") { StopOnDispose = true };
        session.EnableProvider(EtwPresentCapture.DxgiProvider, TraceEventLevel.Verbose, ulong.MaxValue);
        session.EnableProvider(EtwPresentCapture.D3D9Provider, TraceEventLevel.Verbose, ulong.MaxValue);
        session.Source.AllEvents += e =>
        {
            var id = (int)e.ID;
            var present = (e.ProviderGuid == EtwPresentCapture.DxgiProvider && id is DxgiPresentStart or DxgiPresentMpoStart)
                       || (e.ProviderGuid == EtwPresentCapture.D3D9Provider && id == D3D9PresentStart);
            if (!present) return;
            lock (Gate)
            {
                if (!Stamps.TryGetValue(e.ProcessID, out var list)) Stamps[e.ProcessID] = list = new List<double>();
                if (list.Count < MaxStampsPerProcess) list.Add(e.TimeStampRelativeMSec);
            }
        };
        _session = session;
        Task.Run(() => { try { session.Source.Process(); } catch (Exception ex) { Log.Warn("LiveFps", ex.Message); } });
        _idle = new Timer(_ =>
        {
            bool idle;
            lock (Gate) idle = _session != null && DateTime.UtcNow - _lastRead > TimeSpan.FromSeconds(15);
            if (idle) Stop();
        }, null, 5000, 5000);
    }

    /// <summary>Stops the trace (also called when nobody reads for 15 s).</summary>
    public static void Stop()
    {
        TraceEventSession? session;
        Timer? idle;
        lock (Gate)
        {
            session = _session; _session = null;
            idle = _idle; _idle = null;
            Stamps.Clear();
        }
        // Disposed outside the lock: the event thread may be waiting for it.
        try { session?.Dispose(); } catch { /* already stopped */ }
        idle?.Dispose();
    }
}
