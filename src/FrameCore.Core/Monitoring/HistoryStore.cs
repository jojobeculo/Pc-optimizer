namespace FrameCore.Core.Monitoring;

/// <summary>Measures kept over time (same order in memory and in the history files).</summary>
public enum Metric
{
    Cpu, Gpu, Ram, Vram, Disk, NetDown, NetUp, CpuTemp, GpuTemp, CpuClock, CpuPower, GpuClock, GpuPower,
}

/// <summary>
/// Performance history at two resolutions: every sample (about one a second) for the last hour, and 10-second averages
/// for 30 hours ("since the PC was switched on"). About 2 MB for every measure together. Thread-safe.
/// </summary>
public sealed class HistoryStore
{
    public const int Metrics = 13;
    public const int RecentCapacity = 3600;
    public const int StepSeconds = 10;
    public const int LongCapacity = 30 * 3600 / StepSeconds;

    private readonly float[][] _recent = Enumerable.Range(0, Metrics).Select(_ => new float[RecentCapacity]).ToArray();
    private readonly float[][] _long = Enumerable.Range(0, Metrics).Select(_ => new float[LongCapacity]).ToArray();
    private int _rStart, _rCount, _lStart, _lCount;
    private readonly double[] _sum = new double[Metrics];
    private readonly int[] _n = new int[Metrics];
    private long _bucket = -1;
    private readonly object _gate = new();

    /// <summary>Time slot (Unix seconds / 10) of the newest 10-second point.</summary>
    public long LastBucket { get; private set; } = -1;
    public int RecentCount { get { lock (_gate) return _rCount; } }

    public static long BucketOf(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds() / StepSeconds;
    public static DateTime TimeOfBucket(long bucket) => DateTimeOffset.FromUnixTimeSeconds(bucket * StepSeconds).UtcDateTime;

    /// <summary>Adds one sample (NaN = not measured). <paramref name="values"/> follows <see cref="Metric"/>.</summary>
    public void Add(DateTime utc, IReadOnlyList<double> values)
    {
        lock (_gate)
        {
            var at = (_rStart + _rCount) % RecentCapacity;
            if (_rCount == RecentCapacity) _rStart = (_rStart + 1) % RecentCapacity; else _rCount++;
            for (var m = 0; m < Metrics; m++) _recent[m][at] = m < values.Count ? (float)values[m] : float.NaN;

            var b = BucketOf(utc);
            if (_bucket >= 0 && b != _bucket) Flush(b);
            _bucket = b;
            for (var m = 0; m < Metrics && m < values.Count; m++)
                if (!double.IsNaN(values[m])) { _sum[m] += values[m]; _n[m]++; }
        }
    }

    private void Flush(long next)
    {
        var point = new double[Metrics];
        for (var m = 0; m < Metrics; m++) { point[m] = _n[m] > 0 ? _sum[m] / _n[m] : double.NaN; _sum[m] = 0; _n[m] = 0; }
        PushLong(_bucket, point);
        // A pause (sleep, frozen app): empty slots stay empty, up to the whole buffer.
        for (var gap = _bucket + 1; gap < next && gap - _bucket < LongCapacity; gap++) PushLong(gap, null);
    }

    private void PushLong(long bucket, double[]? point)
    {
        var at = (_lStart + _lCount) % LongCapacity;
        if (_lCount == LongCapacity) _lStart = (_lStart + 1) % LongCapacity; else _lCount++;
        for (var m = 0; m < Metrics; m++) _long[m][at] = point == null ? float.NaN : (float)point[m];
        LastBucket = bucket;
    }

    /// <summary>The last <paramref name="count"/> samples of one measure (fewer when the app has just started).</summary>
    public double[] Recent(Metric metric, int count)
    {
        lock (_gate)
        {
            var n = Math.Min(count, _rCount);
            var r = new double[n];
            var src = _recent[(int)metric];
            for (var i = 0; i < n; i++) r[i] = src[(_rStart + _rCount - n + i) % RecentCapacity];
            return r;
        }
    }

    /// <summary>10-second points of one measure: values and the time slot of the first one.</summary>
    public (double[] Values, long FirstBucket) Long(Metric metric)
    {
        lock (_gate)
        {
            var r = new double[_lCount];
            var src = _long[(int)metric];
            for (var i = 0; i < _lCount; i++) r[i] = src[(_lStart + i) % LongCapacity];
            return (r, LastBucket - _lCount + 1);
        }
    }

    /// <summary>
    /// One measure from <paramref name="fromBucket"/> to now in 10-second points: this app's own points, completed by
    /// <paramref name="older"/> (points recorded in the background before the app was opened). Missing slots are NaN.
    /// </summary>
    public double[] Since(Metric metric, long fromBucket, IReadOnlyDictionary<long, float[]>? older = null)
    {
        var (own, first) = Long(metric);
        var last = Math.Max(LastBucket, older is { Count: > 0 } ? older.Keys.Max() : -1);
        if (last < fromBucket) return [];
        var len = (int)Math.Min(last - fromBucket + 1, LongCapacity);
        var start = last - len + 1;
        var r = new double[len];
        for (var i = 0; i < len; i++)
        {
            var b = start + i;
            var k = b - first;
            r[i] = k >= 0 && k < own.Length && !double.IsNaN(own[k]) ? own[k]
                 : older != null && older.TryGetValue(b, out var p) && (int)metric < p.Length ? p[(int)metric] : double.NaN;
        }
        return r;
    }
}

/// <summary>When Windows last started, and the name of the history file for that start.</summary>
public static class BootClock
{
    public static TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64);
    public static DateTime BootUtc => DateTime.UtcNow - Uptime;

    /// <summary>File for this Windows session; two processes computing it a few milliseconds apart get the same name.</summary>
    public static string FileName(DateTime bootUtc) => $"boot-{bootUtc.ToLocalTime():yyyyMMdd-HHmm}.bin";
}

/// <summary>
/// Background history on disk: one record per 10 seconds — the time slot (8 bytes) then every <see cref="Metric"/>
/// as a float (4 bytes each). Written by the optional recorder that starts with Windows, read by the app.
/// </summary>
public static class HistoryFile
{
    public const int RecordSize = 8 + HistoryStore.Metrics * 4;

    public static string Directory => Path.Combine(AppPaths.Root, "History");

    public static void Append(string path, long bucket, IReadOnlyList<double> point)
    {
        var buf = new byte[RecordSize];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 8), bucket);
        for (var m = 0; m < HistoryStore.Metrics; m++)
            BitConverter.TryWriteBytes(buf.AsSpan(8 + m * 4, 4), m < point.Count ? (float)point[m] : float.NaN);
        using var f = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        f.Write(buf);
    }

    public static Dictionary<long, float[]> Read(string path)
    {
        var r = new Dictionary<long, float[]>();
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[RecordSize];
            while (f.Read(buf, 0, RecordSize) == RecordSize)
            {
                var bucket = BitConverter.ToInt64(buf, 0);
                var p = new float[HistoryStore.Metrics];
                for (var m = 0; m < p.Length; m++) p[m] = BitConverter.ToSingle(buf, 8 + m * 4);
                r[bucket] = p;
            }
        }
        catch (Exception ex) { Log.Warn("History", ex.Message); }
        return r;
    }

    /// <summary>Points recorded in the background since Windows started (empty if the recorder was not running).</summary>
    public static Dictionary<long, float[]> ReadCurrentBoot()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return new();
            var boot = BootClock.BootUtc;
            // Accept a file named for a start within 2 minutes of ours (rounding to the minute, clock adjustments).
            foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "boot-*.bin"))
            {
                var stamp = Path.GetFileNameWithoutExtension(file)[5..];
                if (DateTime.TryParseExact(stamp, "yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var t)
                    && Math.Abs((t.ToUniversalTime() - boot).TotalMinutes) <= 2)
                    return Read(file);
            }
        }
        catch (Exception ex) { Log.Warn("History", ex.Message); }
        return new();
    }

    /// <summary>Keeps the last 7 days of files.</summary>
    public static void Prune()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return;
            foreach (var f in System.IO.Directory.EnumerateFiles(Directory, "boot-*.bin"))
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-7)) File.Delete(f);
        }
        catch { }
    }
}
