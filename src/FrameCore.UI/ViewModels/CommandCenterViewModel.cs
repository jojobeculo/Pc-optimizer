using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.Core.Localization;
using FrameCore.Core.Monitoring;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;

namespace FrameCore.UI.ViewModels;

/// <summary>
/// One live measure drawn as an instrument the user can click: a ring (use), a level meter (clock, power, video
/// memory) or a thermometer. Selecting it shows it large with its history and a plain-language explanation.
/// </summary>
public sealed partial class Instrument : ObservableObject
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    /// <summary>"ring", "meter", "hmeter", "thermo".</summary>
    public string Kind { get; init; } = "ring";
    public string Color { get; init; } = "#FF6B2C";
    public string Palette { get; init; } = "heat";
    public Metric? Series { get; init; }
    public string Unit { get; init; } = "";
    public string Format { get; init; } = "0";
    public bool Heat { get; init; }
    /// <summary>History chart scale: fixed 0–100 for shares, 25–105 °C for temperatures, automatic for clocks and power.</summary>
    public double ChartMin { get; init; }
    public double ChartMax { get; init; } = 100;
    public bool ChartAuto { get; init; }
    [ObservableProperty] private string _value = "—";
    [ObservableProperty] private string _sub = "";
    /// <summary>Raw value for the instrument (0–1 for a ring, the measure itself for meters and thermometers).</summary>
    [ObservableProperty] private double _level = double.NaN;
    [ObservableProperty] private double _maximum = 100;
    [ObservableProperty] private double _minimum;
    [ObservableProperty] private IReadOnlyList<MeterMark>? _marks;
    [ObservableProperty] private string _explain = "";
    [ObservableProperty] private bool _isSelected;
    public bool IsRing => Kind == "ring";
    public bool IsMeter => Kind == "meter";
    public bool IsHMeter => Kind == "hmeter";
    public bool IsThermo => Kind == "thermo";
    private Brush? _brush;
    public Brush Brush => _brush ??= Frozen(Color);
    private static Brush Frozen(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
}

/// <summary>One logical processor in the cores grid.</summary>
public sealed partial class CoreTile : ObservableObject
{
    public int Index { get; init; }
    public string Name => Loc.T("cc.core", Index + 1);
    [ObservableProperty] private double _load;
    [ObservableProperty] private string _loadText = "";
    [ObservableProperty] private string _clock = "";
    [ObservableProperty] private bool _isSelected;
}

/// <summary>A program (all its processes together) in the process list.</summary>
public sealed partial class ProgramRow : ObservableObject
{
    public string Key { get; init; } = "";
    public string? Path { get; init; }
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private int _count;
    [ObservableProperty] private double _cpu;
    [ObservableProperty] private long _memory;
    [ObservableProperty] private double _gpu;
    [ObservableProperty] private double _io;
    [ObservableProperty] private TimeSpan _cpuTime;
    [ObservableProperty] private DateTime _started;
    [ObservableProperty] private string? _company;
    [ObservableProperty] private bool _isGame;
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _canClose;
    public List<int> Pids { get; set; } = new();
    public ImageSource? Icon => FileIcons.Of(Path);
    public string CountText => Count > 1 ? Loc.T("cc.proc.count", Count) : "";
    public string CpuText => Cpu < 0.1 ? "0 %" : Cpu.ToString(Cpu < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " %";
    public string MemoryText => BytesConverter.Format(Memory);
    public string GpuText => Gpu < 0.1 ? "—" : Gpu.ToString("0", CultureInfo.CurrentCulture) + " %";
    public string IoText => Io < 1024 ? "—" : BytesConverter.Format((long)Io) + "/s";
    public string CpuTimeText => CommandCenter.Duration(CpuTime);
    public string StartedText => Started == DateTime.MinValue ? "—" : Started.Date == DateTime.Today ? Started.ToString("t", CultureInfo.CurrentCulture) : Started.ToString("g", CultureInfo.CurrentCulture);
    public string Detail => string.Join("\n", new[] { Path, Company, Loc.T("cc.proc.pids", string.Join(", ", Pids.Take(12)) + (Pids.Count > 12 ? "…" : "")) }.Where(s => !string.IsNullOrWhiteSpace(s)));
    /// <summary>Task Manager-like shading: the busier the cell, the warmer its background.</summary>
    public Brush CpuTint => CommandCenter.Tint(Cpu / 100);
    public Brush MemoryTint => CommandCenter.Tint(Memory / 4e9);
    public Brush GpuTint => CommandCenter.Tint(Gpu / 100);
    public Brush IoTint => CommandCenter.Tint(Io / 50e6);

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(CountText));
    partial void OnCpuChanged(double value) { OnPropertyChanged(nameof(CpuText)); OnPropertyChanged(nameof(CpuTint)); }
    partial void OnMemoryChanged(long value) { OnPropertyChanged(nameof(MemoryText)); OnPropertyChanged(nameof(MemoryTint)); }
    partial void OnGpuChanged(double value) { OnPropertyChanged(nameof(GpuText)); OnPropertyChanged(nameof(GpuTint)); }
    partial void OnIoChanged(double value) { OnPropertyChanged(nameof(IoText)); OnPropertyChanged(nameof(IoTint)); }
    partial void OnCpuTimeChanged(TimeSpan value) => OnPropertyChanged(nameof(CpuTimeText));
    partial void OnStartedChanged(DateTime value) => OnPropertyChanged(nameof(StartedText));
}

/// <summary>A program ranked by what it used since it started (since the PC was switched on, for most).</summary>
public sealed record BootUseRow(string Title, string Value, double Share, ImageSource? Icon);

public static class CommandCenter
{
    private static readonly Dictionary<int, SolidColorBrush> Tints = new();

    public static Brush Tint(double share)
    {
        var k = (int)Math.Round(Math.Clamp(share, 0, 1) * 10);
        lock (Tints)
        {
            if (Tints.TryGetValue(k, out var b)) return b;
            b = new SolidColorBrush(Color.FromArgb((byte)(k == 0 ? 0 : 18 + k * 13), 0xFF, 0x8A, 0x3D));
            b.Freeze();
            return Tints[k] = b;
        }
    }

    public static string Duration(TimeSpan t) =>
        t.TotalSeconds < 60 ? Loc.T("cc.dur.s", (int)t.TotalSeconds)
        : t.TotalMinutes < 60 ? Loc.T("cc.dur.ms", (int)t.TotalMinutes, t.Seconds)
        : Loc.T("cc.dur.hm", (int)t.TotalHours, t.Minutes);

    /// <summary>Averages consecutive points so a long range is drawn with at most <paramref name="max"/> points.</summary>
    public static (double[] Values, int Factor) Downsample(double[] values, int max)
    {
        if (values.Length <= max) return (values, 1);
        var f = (int)Math.Ceiling(values.Length / (double)max);
        var r = new double[(values.Length + f - 1) / f];
        for (var i = 0; i < r.Length; i++)
        {
            double sum = 0; var n = 0;
            for (var j = i * f; j < Math.Min(values.Length, (i + 1) * f); j++) if (!double.IsNaN(values[j])) { sum += values[j]; n++; }
            r[i] = n > 0 ? sum / n : double.NaN;
        }
        return (r, f);
    }
}

public sealed partial class HardwareViewModel
{
    // ------------------------------------------------------------------ shared: history range
    /// <summary>"1m", "10m", "1h" or "boot" (since Windows started).</summary>
    [ObservableProperty] private string _range = "10m";
    [ObservableProperty] private string _uptimeText = "";
    [ObservableProperty] private string _coverageText = "";
    [ObservableProperty] private bool _coverageIncomplete;
    private Dictionary<long, float[]> _older = new();
    private DateTime _olderReadAt;

    private bool _rangeByUser, _settingRange;
    partial void OnRangeChanged(string value)
    {
        if (!_settingRange) _rangeByUser = true;
        if (_shell.Monitoring.Last is { } s) RefreshCharts(s);
    }

    /// <summary>
    /// Until the user picks a range: the shortest one that holds what has been measured, so the curve fills the chart
    /// instead of being a sliver on its right edge just after FrameCore starts.
    /// </summary>
    private void AutoRange()
    {
        if (_rangeByUser) return;
        var n = _shell.Monitoring.History.RecentCount;
        var pick = n < 90 ? "1m" : n < 900 ? "10m" : "1h";
        if (pick == Range) return;
        _settingRange = true;
        try { Range = pick; } finally { _settingRange = false; }
    }

    /// <summary>One measure over the chosen range, ready to draw (seconds per point for the hover text).</summary>
    private (double[] Values, double SecondsPerPoint, int Capacity) SeriesFor(Metric m)
    {
        var h = _shell.Monitoring.History;
        if (Range == "boot")
        {
            if (DateTime.UtcNow - _olderReadAt > TimeSpan.FromSeconds(60)) { _older = HistoryFile.ReadCurrentBoot(); _olderReadAt = DateTime.UtcNow; }
            // From the switch-on (at most 30 h back): the time axis always spans the whole session, empty where nothing was recorded.
            var nowBucket = HistoryStore.BucketOf(DateTime.UtcNow);
            var from = Math.Max(HistoryStore.BucketOf(BootClock.BootUtc), nowBucket - HistoryStore.LongCapacity + 1);
            var raw = h.Since(m, from, _older);
            var span = (int)(nowBucket - from + 1);
            if (raw.Length < span) raw = Enumerable.Repeat(double.NaN, span - raw.Length).Concat(raw).ToArray();
            var (v, f) = CommandCenter.Downsample(raw, 900);
            return (v, HistoryStore.StepSeconds * f, v.Length);
        }
        var count = Range switch { "1m" => 60, "1h" => 3600, _ => 600 };
        var (values, factor) = CommandCenter.Downsample(h.Recent(m, count), 900);
        // The chart keeps the full width of the range even when the app has just started (the curve grows from the right).
        return (values, factor, (int)Math.Ceiling(count / (double)factor));
    }

    // ------------------------------------------------------------------ overview: six measures, one big chart
    public ObservableCollection<Instrument> Overview { get; } = new();
    [ObservableProperty] private Instrument? _overviewSelected;
    [ObservableProperty] private double[] _mainSeries = [];
    [ObservableProperty] private double[] _mainSeries2 = [];
    [ObservableProperty] private double _mainSeconds = 1;
    [ObservableProperty] private int _mainCapacity = 600;
    [ObservableProperty] private double _mainMax = 100;
    [ObservableProperty] private bool _mainAutoScale;
    [ObservableProperty] private string _mainMin = "—";
    [ObservableProperty] private string _mainAvg = "—";
    [ObservableProperty] private string _mainPeak = "—";
    [ObservableProperty] private string _mainLegend2 = "";
    [ObservableProperty] private string _rangeStart = "";

    // ------------------------------------------------------------------ CPU / GPU / RAM instruments
    public ObservableCollection<Instrument> CpuInstruments { get; } = new();
    public ObservableCollection<Instrument> GpuInstruments { get; } = new();
    public ObservableCollection<Instrument> RamInstruments { get; } = new();
    [ObservableProperty] private Instrument? _detail;
    [ObservableProperty] private double[] _detailSeries = [];
    [ObservableProperty] private double _detailSeconds = 1;
    [ObservableProperty] private int _detailCapacity = 600;
    public ObservableCollection<CoreTile> Cores { get; } = new();
    [ObservableProperty] private CoreTile? _selectedCore;
    [ObservableProperty] private double[] _coreSeries = [];
    [ObservableProperty] private string _coreDetail = "";
    [ObservableProperty] private bool _showTechnical;

    private void BuildInstruments()
    {
        if (Overview.Count > 0) return;
        Instrument I(string key, string kind, string color, Metric? series, string unit = "", string format = "0", string palette = "heat", bool heat = false) =>
            new()
            {
                Key = key, Label = Loc.T("cc.i." + key), Kind = kind, Color = color, Series = series, Unit = unit, Format = format, Palette = palette, Heat = heat,
                ChartMin = heat ? 25 : 0, ChartMax = heat ? 105 : 100,
                ChartAuto = series is Metric.CpuClock or Metric.GpuClock or Metric.CpuPower or Metric.GpuPower or Metric.NetDown or Metric.NetUp,
            };
        foreach (var i in new[]
        {
            I("ov.cpu", "card", "#FF6B2C", Metric.Cpu, " %"), I("ov.gpu", "card", "#2F7BF6", Metric.Gpu, " %"), I("ov.ram", "card", "#8B5CF6", Metric.Ram, " %"),
            I("ov.disk", "card", "#12A89A", Metric.Disk, " %"), I("ov.net", "card", "#0EA5E9", Metric.NetDown), I("ov.temp", "card", "#EF4444", Metric.CpuTemp, " °C", heat: true),
        }) Overview.Add(i);
        OverviewSelected = Overview[0];
        Overview[0].IsSelected = true;
        foreach (var i in new[]
        {
            I("cpu.load", "ring", "#FF6B2C", Metric.Cpu, " %"), I("cpu.clock", "meter", "#FF6B2C", Metric.CpuClock, " GHz", "0.00", "brand"),
            I("cpu.temp", "thermo", "#EF4444", Metric.CpuTemp, " °C", heat: true), I("cpu.power", "meter", "#F5A300", Metric.CpuPower, " W", palette: "heat"),
        }) CpuInstruments.Add(i);
        foreach (var i in new[]
        {
            I("gpu.load", "ring", "#2F7BF6", Metric.Gpu, " %"), I("gpu.clock", "meter", "#2F7BF6", Metric.GpuClock, " MHz", palette: "cool"),
            I("gpu.temp", "thermo", "#EF4444", Metric.GpuTemp, " °C", heat: true), I("gpu.power", "meter", "#F5A300", Metric.GpuPower, " W"),
            I("gpu.vram", "hmeter", "#8B5CF6", Metric.Vram, " %", palette: "violet"),
        }) GpuInstruments.Add(i);
        foreach (var i in new[]
        {
            I("ram.used", "ring", "#8B5CF6", Metric.Ram, " %"), I("ram.commit", "hmeter", "#8B5CF6", null, " %", palette: "violet"),
        }) RamInstruments.Add(i);
    }

    private ObservableCollection<Instrument> InstrumentsOf(string section) => section switch { "gpu" => GpuInstruments, "ram" => RamInstruments, _ => CpuInstruments };

    [RelayCommand]
    private void SelectInstrument(Instrument? i)
    {
        if (i == null) return;
        if (i.Kind == "card")
        {
            foreach (var o in Overview) o.IsSelected = ReferenceEquals(o, i);
            OverviewSelected = i;
        }
        else
        {
            foreach (var o in InstrumentsOf(Section)) o.IsSelected = ReferenceEquals(o, i);
            Detail = i;
        }
        if (_shell.Monitoring.Last is { } s) RefreshCharts(s);
    }

    [RelayCommand]
    private void SelectCore(CoreTile? c)
    {
        if (c == null) return;
        foreach (var x in Cores) x.IsSelected = ReferenceEquals(x, c) && !ReferenceEquals(SelectedCore, c);
        SelectedCore = ReferenceEquals(SelectedCore, c) ? null : c;
        if (_shell.Monitoring.Last is { } s) RefreshCores(s);
    }

    private void OnSectionSwitched(string newValue)
    {
        var list = InstrumentsOf(newValue);
        Detail = list.FirstOrDefault(i => i.IsSelected);
        if (newValue is "cpu" or "gpu" or "ram" && Detail == null && list.Count > 0) { list[0].IsSelected = true; Detail = list[0]; }
        if (_shell.Monitoring.Last is { } s) RefreshCharts(s);
        if (newValue == "processes") RefreshProcesses();
    }

    /// <summary>Live values of every instrument (called every sample).</summary>
    private void UpdateInstruments(MonitorSnapshot s)
    {
        BuildInstruments();
        var m = _shell.Monitoring;
        var g = s.PrimaryGpu;
        var profile = _shell.Diagnostic?.Profile;
        string F(double? v, string f) => v is { } x && !double.IsNaN(x) ? x.ToString(f, CultureInfo.CurrentCulture) : "—";

        foreach (var o in Overview)
        {
            switch (o.Key)
            {
                case "ov.cpu": o.Value = F(s.Cpu.TotalPercent, "0") + " %"; o.Sub = s.Cpu.EffectiveMhz is { } mhz ? (mhz / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " GHz" : ""; break;
                case "ov.gpu": o.Value = F(g?.UtilizationPercent, "0") + " %"; o.Sub = g?.DedicatedUsedBytes is { } u ? Loc.T("cc.sub.vram", BytesConverter.Format(u)) : ""; break;
                case "ov.ram": o.Value = F(s.Memory.UsedPercent, "0") + " %"; o.Sub = BytesConverter.Format(s.Memory.UsedBytes) + " / " + BytesConverter.Format(s.Memory.TotalBytes); break;
                case "ov.disk": o.Value = F(s.DiskActivePercent, "0") + " %"; o.Sub = Loc.T("cc.sub.disk", Rate(s.DiskReadBytesPerSec), Rate(s.DiskWriteBytesPerSec)); break;
                case "ov.net": o.Value = Rate(s.NetDownBytesPerSec); o.Sub = Loc.T("cc.sub.up", Rate(s.NetUpBytesPerSec)); break;
                case "ov.temp": o.Value = F(s.CpuTemp, "0") + " °C"; o.Sub = s.GpuTemp is { } gt ? Loc.T("cc.sub.gpuTemp", gt.ToString("0", CultureInfo.CurrentCulture)) : Loc.T("cc.sub.noGpuTemp"); break;
            }
        }

        // Processor
        var maxMhz = Math.Max(Math.Max(profile?.Cpu.MaxMhz ?? 0, m.CpuClockPeakMhz * 1.06), (profile?.Cpu.BaseMhz ?? 2000) * 1.35);
        var top = Math.Ceiling(maxMhz / 500) * 0.5;
        foreach (var i in CpuInstruments)
            switch (i.Key)
            {
                case "cpu.load":
                    i.Level = (s.Cpu.TotalPercent ?? double.NaN) / 100; i.Value = F(s.Cpu.TotalPercent, "0"); i.Sub = " %";
                    i.Explain = Loc.T("cc.x.cpuLoad", F(s.Cpu.TotalPercent, "0"), F(s.Cpu.MaxCorePercent, "0"));
                    break;
                case "cpu.clock":
                    var ghz = s.Cpu.EffectiveMhz / 1000;
                    i.Minimum = 0; i.Maximum = top; i.Level = ghz ?? double.NaN; i.Value = F(ghz, "0.00"); i.Sub = " GHz";
                    var marks = new List<MeterMark>();
                    if (profile?.Cpu.BaseMhz is { } b && b > 0) marks.Add(new(b / 1000.0, Loc.T("cc.mark.base", (b / 1000.0).ToString("0.0", CultureInfo.CurrentCulture))));
                    if (m.CpuClockPeakMhz > 0) marks.Add(new(m.CpuClockPeakMhz / 1000, Loc.T("cc.mark.peak", (m.CpuClockPeakMhz / 1000).ToString("0.0", CultureInfo.CurrentCulture))));
                    i.Marks = marks;
                    i.Explain = ghz is { } x ? Loc.T("cc.x.cpuClock", x.ToString("0.00", CultureInfo.CurrentCulture), (100 * x / top).ToString("0", CultureInfo.CurrentCulture), top.ToString("0.0", CultureInfo.CurrentCulture)) : Loc.T("cc.x.none");
                    break;
                case "cpu.temp":
                    i.Level = s.CpuTemp ?? double.NaN; i.Value = F(s.CpuTemp, "0"); i.Sub = " °C";
                    i.Explain = s.CpuTemp is { } t ? Loc.T("cc.x.cpuTemp", t.ToString("0", CultureInfo.CurrentCulture), Loc.T("temp.level." + TempScale.Level(t, gpu: false))) : Loc.T("cc.x.noTemp");
                    break;
                case "cpu.power":
                    var w = s.CpuPowerW is > 0 ? s.CpuPowerW : null;
                    i.Minimum = 0; i.Maximum = Math.Max(65, Math.Ceiling(m.CpuPowerPeakW * 1.2 / 25) * 25); i.Level = w ?? double.NaN; i.Value = F(w, "0"); i.Sub = " W";
                    i.Explain = w is { } pw ? Loc.T("cc.x.cpuPower", pw.ToString("0", CultureInfo.CurrentCulture), m.CpuPowerPeakW.ToString("0", CultureInfo.CurrentCulture)) : Loc.T("cc.x.noPower");
                    break;
            }

        // Graphics card
        var gpuTop = Math.Max(2000, Math.Ceiling(m.GpuClockPeakMhz * 1.08 / 250) * 250);
        foreach (var i in GpuInstruments)
            switch (i.Key)
            {
                case "gpu.load":
                    i.Level = (g?.UtilizationPercent ?? double.NaN) / 100; i.Value = F(g?.UtilizationPercent, "0"); i.Sub = " %";
                    i.Explain = Loc.T("cc.x.gpuLoad", F(g?.UtilizationPercent, "0"));
                    break;
                case "gpu.clock":
                    i.Minimum = 0; i.Maximum = gpuTop; i.Level = g?.CoreClockMhz ?? double.NaN; i.Value = F(g?.CoreClockMhz, "0"); i.Sub = " MHz";
                    i.Marks = m.GpuClockPeakMhz > 0 ? [new(m.GpuClockPeakMhz, Loc.T("cc.mark.peakMhz", m.GpuClockPeakMhz.ToString("0", CultureInfo.CurrentCulture)))] : [];
                    i.Explain = g?.CoreClockMhz is { } c ? Loc.T("cc.x.gpuClock", c.ToString("0", CultureInfo.CurrentCulture)) : Loc.T("cc.x.none");
                    break;
                case "gpu.temp":
                    var gtemp = g?.TemperatureC ?? s.GpuTemp;
                    i.Level = gtemp ?? double.NaN; i.Value = F(gtemp, "0"); i.Sub = " °C";
                    i.Explain = gtemp is { } t ? Loc.T("cc.x.gpuTemp", t.ToString("0", CultureInfo.CurrentCulture), Loc.T("temp.level." + TempScale.Level(t, gpu: true))) : Loc.T("cc.x.noTemp");
                    break;
                case "gpu.power":
                    var gw = g?.PowerW is > 0 ? g.PowerW : null;
                    var limit = g?.PowerLimitW is > 0 ? g.PowerLimitW!.Value : Math.Max(150, Math.Ceiling(m.GpuPowerPeakW * 1.2 / 50) * 50);
                    i.Minimum = 0; i.Maximum = limit; i.Level = gw ?? double.NaN; i.Value = F(gw, "0"); i.Sub = " W";
                    i.Marks = g?.PowerLimitW is > 0 ? [new(limit, Loc.T("cc.mark.limit", limit.ToString("0", CultureInfo.CurrentCulture)))] : [];
                    i.Explain = gw is { } p2 ? Loc.T("cc.x.gpuPower", p2.ToString("0", CultureInfo.CurrentCulture), limit.ToString("0", CultureInfo.CurrentCulture)) : Loc.T("cc.x.noPower");
                    break;
                case "gpu.vram":
                    i.Minimum = 0; i.Maximum = 100; i.Level = s.VramPercent ?? double.NaN; i.Value = F(s.VramPercent, "0"); i.Sub = " %";
                    i.Explain = g?.DedicatedUsedBytes is { } used && g.DedicatedTotalBytes is { } total
                        ? Loc.T("cc.x.vram", BytesConverter.Format(used), BytesConverter.Format(total)) : Loc.T("cc.x.none");
                    break;
            }

        // Memory
        foreach (var i in RamInstruments)
            switch (i.Key)
            {
                case "ram.used":
                    i.Level = s.Memory.UsedPercent / 100; i.Value = F(s.Memory.UsedPercent, "0"); i.Sub = " %";
                    i.Explain = Loc.T("cc.x.ram", BytesConverter.Format(s.Memory.UsedBytes), BytesConverter.Format(s.Memory.TotalBytes), BytesConverter.Format(s.Memory.StandbyBytes));
                    break;
                case "ram.commit":
                    var pct = s.Memory.CommitLimitBytes > 0 ? 100.0 * s.Memory.CommitBytes / s.Memory.CommitLimitBytes : double.NaN;
                    i.Minimum = 0; i.Maximum = 100; i.Level = pct; i.Value = F(pct, "0"); i.Sub = " %";
                    i.Explain = Loc.T("cc.x.commit", BytesConverter.Format(s.Memory.CommitBytes), BytesConverter.Format(s.Memory.CommitLimitBytes));
                    break;
            }
        RefreshCores(s);
    }

    private static string Rate(double? bytesPerSec) => bytesPerSec is { } b ? BytesConverter.Format((long)b) + "/s" : "—";

    private void RefreshCores(MonitorSnapshot s)
    {
        var loads = s.Cpu.PerCore; var mhz = s.Cpu.PerCoreMhz;
        if (Cores.Count != loads.Count) { Cores.Clear(); for (var i = 0; i < loads.Count; i++) Cores.Add(new CoreTile { Index = i }); }
        for (var i = 0; i < loads.Count; i++)
        {
            Cores[i].Load = loads[i];
            Cores[i].LoadText = loads[i].ToString("0", CultureInfo.CurrentCulture) + " %";
            Cores[i].Clock = i < mhz.Count && mhz[i] > 0 ? (mhz[i] / 1000).ToString("0.0", CultureInfo.CurrentCulture) + " GHz" : "";
        }
        if (SelectedCore is { } c && c.Index < _shell.Monitoring.CoreHistory.Length)
        {
            CoreSeries = _shell.Monitoring.CoreHistory[c.Index].Snapshot();
            CoreDetail = Loc.T("cc.coreDetail", c.Index + 1, c.LoadText, string.IsNullOrEmpty(c.Clock) ? "—" : c.Clock,
                CoreSeries.Where(v => !double.IsNaN(v)).DefaultIfEmpty(0).Average().ToString("0", CultureInfo.CurrentCulture));
        }
    }

    /// <summary>Charts for the visible section and range.</summary>
    private void RefreshCharts(MonitorSnapshot s)
    {
        UptimeText = Loc.T("cc.uptime", GameCenterService.Span(BootClock.Uptime), BootClock.BootUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture));
        var since = DateTime.Now - Process.GetCurrentProcess().StartTime;
        CoverageIncomplete = Range == "boot" && _older.Count == 0 && since < BootClock.Uptime - TimeSpan.FromMinutes(2);
        CoverageText = CoverageIncomplete ? Loc.T("cc.coverage", Process.GetCurrentProcess().StartTime.ToString("t", CultureInfo.CurrentCulture)) : "";
        RangeStart = Range switch
        {
            "1m" => Loc.T("cc.range.start.1m"), "1h" => Loc.T("cc.range.start.1h"),
            "boot" => Loc.T("cc.range.start.boot", BootClock.BootUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)),
            _ => Loc.T("cc.range.start.10m"),
        };
        if (Section == "overview" && OverviewSelected is { Series: { } metric } sel)
        {
            var (v, sec, cap) = SeriesFor(metric);
            MainSeconds = sec;
            MainCapacity = cap;
            MainAutoScale = sel.Key == "ov.net";
            MainMax = sel.Key == "ov.temp" ? 105 : 100;
            MainSeries2 = sel.Key switch
            {
                "ov.temp" => SeriesFor(Metric.GpuTemp).Values,
                "ov.net" => SeriesFor(Metric.NetUp).Values,
                _ => [],
            };
            MainLegend2 = sel.Key switch { "ov.temp" => Loc.T("cc.legend.temp"), "ov.net" => Loc.T("cc.legend.net"), _ => "" };
            MainSeries = v;
            var known = v.Where(x => !double.IsNaN(x)).ToList();
            string Fmt(double x) => sel.Key == "ov.net" ? Rate(x) : x.ToString("0", CultureInfo.CurrentCulture) + sel.Unit;
            MainMin = known.Count > 0 ? Fmt(known.Min()) : "—";
            MainAvg = known.Count > 0 ? Fmt(known.Average()) : "—";
            MainPeak = known.Count > 0 ? Fmt(known.Max()) : "—";
        }
        if (Section is "cpu" or "gpu" or "ram" && Detail is { Series: { } dm })
        {
            var (v, sec, cap) = SeriesFor(dm);
            DetailSeconds = sec;
            DetailCapacity = cap;
            DetailSeries = dm == Metric.CpuClock ? v.Select(x => x / 1000).ToArray() : v;
        }
    }

    // ------------------------------------------------------------------ processes
    public ObservableCollection<ProgramRow> Apps { get; } = new();
    public ObservableCollection<ProgramRow> Background { get; } = new();
    public ObservableCollection<BootUseRow> BootCpu { get; } = new();
    public ObservableCollection<BootUseRow> BootIo { get; } = new();
    private readonly Dictionary<string, ProgramRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"cpu", "memory", "gpu", "io", "time".</summary>
    [ObservableProperty] private string _processSort = "cpu";
    [ObservableProperty] private string _processFilter = "";
    [ObservableProperty] private string _processSummary = "";
    [ObservableProperty] private string _netSinceBoot = "";
    [ObservableProperty] private bool _showAllBackground;

    partial void OnProcessSortChanged(string value) => RefreshProcesses();
    partial void OnProcessFilterChanged(string value) => RefreshProcesses();
    partial void OnShowAllBackgroundChanged(bool value) => RefreshProcesses();

    private void OnActivity() => ShellViewModel.Ui(() => { if (Section == "processes") RefreshProcesses(); });

    private void RefreshProcesses()
    {
        var procs = _shell.Activity.Processes;
        if (procs.Count == 0) return;
        var games = _shell.GameCenter.Library.Where(g => g.InstallDir != null).Select(g => g.InstallDir!.TrimEnd('\\') + "\\").ToList();
        var nowPlaying = _shell.NowPlaying.IsPlaying ? _shell.NowPlaying.Pid : -1;
        var groups = procs.Where(p => p.Pid > 4)
            .GroupBy(p => (p.Path ?? p.Name).ToLowerInvariant())
            .Select(g =>
            {
                var first = g.OrderByDescending(x => x.HasWindow).ThenBy(x => x.StartedLocal).First();
                return (Key: g.Key, Items: g.ToList(), First: first, HasWindow: g.Any(x => x.HasWindow));
            }).ToList();
        var filter = ProcessFilter.Trim();
        double SortValue(ProgramRow r) => ProcessSort switch
        {
            "memory" => r.Memory, "gpu" => r.Gpu, "io" => r.Io, "time" => r.CpuTime.TotalSeconds, _ => r.Cpu + r.Gpu / 1000,
        };
        var apps = new List<ProgramRow>(); var bg = new List<ProgramRow>();
        foreach (var g in groups)
        {
            if (!_rows.TryGetValue(g.Key, out var row)) _rows[g.Key] = row = new ProgramRow { Key = g.Key, Path = g.First.Path };
            row.Title = g.First.Title;
            row.Count = g.Items.Count;
            row.Cpu = g.Items.Sum(x => x.CpuPercent);
            row.Memory = g.Items.Sum(x => x.MemoryBytes);
            row.Gpu = Math.Min(100, g.Items.Sum(x => x.GpuPercent));
            row.Io = g.Items.Sum(x => x.IoBytesPerSec);
            row.CpuTime = TimeSpan.FromTicks(g.Items.Sum(x => x.CpuTime.Ticks));
            row.Started = g.Items.Min(x => x.StartedLocal);
            row.Company = g.First.Company;
            row.Pids = g.Items.Select(x => x.Pid).ToList();
            row.IsGame = g.Items.Any(x => x.Pid == nowPlaying) || g.First.Path != null && games.Any(d => g.First.Path.StartsWith(d, StringComparison.OrdinalIgnoreCase));
            row.CanClose = !g.Items.Any(x => x.IsSystem) && g.First.Path != null
                           && !g.First.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)
                           && g.Items.All(x => x.Pid != Environment.ProcessId);
            if (filter.Length > 0 && !row.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase) && !(row.Path?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)) continue;
            (g.HasWindow ? apps : bg).Add(row);
        }
        var alive = groups.Select(g => g.Key).ToHashSet();
        foreach (var dead in _rows.Keys.Where(k => !alive.Contains(k)).ToList()) _rows.Remove(dead);
        Sync(Apps, apps.OrderByDescending(SortValue).ToList());
        Sync(Background, bg.OrderByDescending(SortValue).Take(ShowAllBackground ? 1000 : 25).ToList());
        ProcessSummary = Loc.T("cc.proc.summary", apps.Count, bg.Count, procs.Count);

        // Since start: who used the processor and the disk the most (the programs still running).
        var byTime = groups.Select(g => (g.First, Cpu: g.Items.Sum(x => x.CpuTime.TotalSeconds), Io: g.Items.Sum(x => (double)x.IoTotalBytes)))
            .Where(x => x.First.Name is not ("Idle" or "System" or "Registry" or "Memory Compression")).ToList();
        var maxCpu = byTime.Select(x => x.Cpu).DefaultIfEmpty(1).Max();
        var maxIo = byTime.Select(x => x.Io).DefaultIfEmpty(1).Max();
        BootCpu.Clear();
        foreach (var x in byTime.OrderByDescending(x => x.Cpu).Take(6))
            BootCpu.Add(new BootUseRow(x.First.Title, CommandCenter.Duration(TimeSpan.FromSeconds(x.Cpu)), x.Cpu / Math.Max(1e-9, maxCpu), FileIcons.Of(x.First.Path)));
        BootIo.Clear();
        foreach (var x in byTime.OrderByDescending(x => x.Io).Take(6))
            BootIo.Add(new BootUseRow(x.First.Title, BytesConverter.Format((long)x.Io), x.Io / Math.Max(1e-9, maxIo), FileIcons.Of(x.First.Path)));
        try
        {
            long rx = 0, tx = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)))
            {
                var st = n.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent;
            }
            NetSinceBoot = Loc.T("cc.netSinceBoot", BytesConverter.Format(rx), BytesConverter.Format(tx));
        }
        catch { NetSinceBoot = ""; }
    }

    /// <summary>Puts <paramref name="target"/> in the collection keeping existing rows (no flicker, expanded rows stay open).</summary>
    private static void Sync(ObservableCollection<ProgramRow> col, List<ProgramRow> target)
    {
        for (var i = 0; i < target.Count; i++)
        {
            if (i < col.Count && ReferenceEquals(col[i], target[i])) continue;
            var j = col.IndexOf(target[i]);
            if (j >= 0) col.Move(j, i); else col.Insert(i, target[i]);
        }
        while (col.Count > target.Count) col.RemoveAt(col.Count - 1);
    }

    [RelayCommand]
    private void ShowMemoryUsers() { ProcessSort = "memory"; Section = "processes"; }

    [RelayCommand] private void ToggleProcess(ProgramRow? r) { if (r != null) r.IsExpanded = !r.IsExpanded; }

    [RelayCommand]
    private void EndProcess(ProgramRow? r)
    {
        if (r == null || !r.CanClose) return;
        if (!Dialogs.Confirm(Loc.T("cc.end.title", r.Title), Loc.T("cc.end.confirm"), Loc.T("cc.end.ok"), true)) return;
        var failed = 0;
        foreach (var pid in r.Pids)
            try { using var p = Process.GetProcessById(pid); p.Kill(); }
            catch { failed++; }
        if (failed > 0) Dialogs.Info(Loc.T("cc.end.title", r.Title), Loc.T("cc.end.denied"));
        RefreshProcesses();
    }
}
