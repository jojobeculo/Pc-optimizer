using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.BenchmarkManager.QuickBench;
using FrameCore.Core.Localization;
using FrameCore.Core.Models;
using FrameCore.CpuManager;
using FrameCore.GpuManager;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;

namespace FrameCore.UI.ViewModels;

/// <summary>One step of a long operation (shown by the step progress indicator). Fraction is real or null (unknown).</summary>
public sealed partial class StepItem : ObservableObject
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>pending | active | done | failed | skipped</summary>
    [ObservableProperty] private string _state = "pending";
    [ObservableProperty] private double _fraction;
    [ObservableProperty] private string _detail = "";
}

/// <summary>One bar of a small chart: value, height (0–1), tooltip; IsCurrent highlights the run being shown.</summary>
public sealed class ChartBar
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public double Fraction { get; init; }
    public bool IsCurrent { get; init; }
    public string Tip { get; init; } = "";
    public QuickRunRow? Run { get; init; }
    /// <summary>Bar colour: the component colour for the run shown, its pale version for earlier runs.</summary>
    public System.Windows.Media.Brush Fill { get; init; } = Palette.Neutral;
}

/// <summary>One temperature tile of the benchmark (value coloured with the temperature scale, plain-language level).</summary>
public sealed class TempTile
{
    public string Name { get; init; } = "";
    public double Value { get; init; } = double.NaN;
    public string ValueText => double.IsNaN(Value) ? "—" : Value.ToString("0", CultureInfo.CurrentCulture) + " °C";
    public string Level { get; init; } = "";
    public System.Windows.Media.Brush Brush => TempScale.BrushAt(Value);
    public IReadOnlyList<double> Series { get; init; } = Array.Empty<double>();
    public bool HasSeries => Series.Count >= 2;
}

/// <summary>A measured value, readable at a glance and expandable (click) into what it means, every repetition and its history.</summary>
public sealed partial class MetricRow : ObservableObject
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Component { get; init; } = "";
    public string Value { get; init; } = "";
    public string Spread { get; init; } = "";
    public string Unit { get; init; } = "";
    public string Note { get; init; } = "";
    /// <summary>One sentence: what the measurement means for the player.</summary>
    public string What { get; init; } = "";
    public string Noise { get; init; } = "";
    public bool Measured { get; init; } = true;
    public IReadOnlyList<double> Samples { get; init; } = Array.Empty<double>();
    public double Median { get; init; } = double.NaN;
    public double CiLow { get; init; } = double.NaN;
    public double CiHigh { get; init; } = double.NaN;
    public bool HasSamples => Samples.Count > 1;
    /// <summary>Medians of this measurement in the previous benchmarks of this PC (oldest first).</summary>
    public IReadOnlyList<ChartBar> History { get; init; } = Array.Empty<ChartBar>();
    public bool HasHistory => History.Count >= 2;
    public bool HasWhat => What.Length > 0;
    /// <summary>Component key (Cpu, Gpu…) and its colour.</summary>
    public string ComponentKey { get; init; } = "";
    public System.Windows.Media.Brush Tint { get; init; } = Palette.Neutral;
    public System.Windows.Media.Brush TintSoft { get; init; } = Palette.NeutralSoft;
    /// <summary>What the unit means, in plain words ("points de calcul par seconde…").</summary>
    public string UnitHelp { get; init; } = "";
    public bool HasUnitHelp => UnitHelp.Length > 0;
    public bool HigherIsBetter { get; init; } = true;
    [ObservableProperty] private bool _isExpanded;
}

/// <summary>Summary card for one component: main figure, what it is for, trend against the previous benchmark.</summary>
public sealed partial class ComponentCard : ObservableObject
{
    public string ComponentKey { get; init; } = "";
    public System.Windows.Media.Brush Tint { get; init; } = Palette.Neutral;
    public System.Windows.Media.Brush TintSoft { get; init; } = Palette.NeutralSoft;
    public string UnitHelp { get; init; } = "";
    /// <summary>The explanation is shown only when asked (small "What is it?" link).</summary>
    [ObservableProperty] private bool _showWhat;
    public string Icon { get; init; } = "Icon.Chip";
    public string Name { get; init; } = "";
    public string What { get; init; } = "";
    public string Headline { get; init; } = "";
    public string Value { get; init; } = "—";
    public string Unit { get; init; } = "";
    public string Trend { get; init; } = "";
    /// <summary>Success | Danger | Warning | Neutral.</summary>
    public string TrendKey { get; init; } = "Neutral";
    public IReadOnlyList<ChartBar> History { get; init; } = Array.Empty<ChartBar>();
    public bool HasHistory => History.Count >= 2;
}

public sealed partial class ComparisonRow : ObservableObject
{
    public string Name { get; init; } = "";
    public string Before { get; init; } = "";
    public string After { get; init; } = "";
    public string Absolute { get; init; } = "";
    public string Percent { get; init; } = "";
    public string Verdict { get; init; } = "";
    /// <summary>Improved | Regressed | WithinNoise | Inconclusive | NotComparable — drives the colour.</summary>
    public string VerdictKey { get; init; } = "";
    public string Confidence { get; init; } = "";
    public double BeforeFraction { get; init; } = double.NaN;
    public double AfterFraction { get; init; } = double.NaN;
    /// <summary>Before = pale component colour, after = component colour.</summary>
    public System.Windows.Media.Brush BeforeBrush { get; init; } = Palette.NeutralSoft;
    public System.Windows.Media.Brush AfterBrush { get; init; } = Palette.Neutral;
    public string What { get; init; } = "";
    public string Direction { get; init; } = "";
    public string Noise { get; init; } = "";
    [ObservableProperty] private bool _isExpanded;
}

public sealed class QuickRunRow
{
    public QuickBenchResult Result { get; init; } = null!;
    public string Title => $"{Result.StartedUtc.ToLocalTime():g} · {Result.Label}";
    public override string ToString() => Title;
    public string Detail => Loc.T("quick.mode.short." + Result.Mode) + " · "
        + Loc.T("quick.history.detail", Result.Metrics.Count(m => m.Measured), Math.Round(Result.Duration.TotalMinutes, 1), Result.ActiveTweakIds.Count)
        + (Result.Stress is { } st ? " · " + Loc.T(st.Passed ? "quick.history.stressOk" : "quick.history.stressKo") : "");
}

/// <summary>Quick benchmark (~5 min), before/after comparison and the benchmark lab.</summary>
public sealed partial class QuickBenchViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private CancellationTokenSource? _cts;

    public ObservableCollection<StepItem> Steps { get; } = new();
    public ObservableCollection<MetricRow> Metrics { get; } = new();
    public ObservableCollection<ComparisonRow> Comparison { get; } = new();
    public ObservableCollection<QuickRunRow> History { get; } = new();
    /// <summary>The before/after pickers only make sense with two benchmarks or more.</summary>
    public bool CanCompare => History.Count >= 2;
    public ObservableCollection<MetricRow> LabResults { get; } = new();
    public ObservableCollection<ComponentCard> Components { get; } = new();
    /// <summary>History chart: the measurements that can be charted, and the bars of the chosen one.</summary>
    public ObservableCollection<KeyValuePair<string, string>> ChartMetrics { get; } = new();
    public ObservableCollection<ChartBar> ChartBars { get; } = new();
    [ObservableProperty] private string _chartMetric = "cpu.multi";
    [ObservableProperty] private string _comparisonSummary = "";

    [ObservableProperty] private string _mode = "standard";
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private bool _running;
    [ObservableProperty] private double _overall;
    [ObservableProperty] private string _currentStep = "";
    [ObservableProperty] private string _thermalText = "";
    [ObservableProperty] private string _throttleText = "";
    [ObservableProperty] private string _throttleKey = "Unknown";
    /// <summary>Complete mode: result of the combined CPU + GPU stress (empty for the other modes).</summary>
    [ObservableProperty] private string _stressText = "";
    [ObservableProperty] private string _stressKey = "Neutral";
    [ObservableProperty] private string _indexText = "";
    [ObservableProperty] private double _indexValue = double.NaN;
    [ObservableProperty] private string _comparisonTitle = "";
    [ObservableProperty] private QuickRunRow? _compareBefore;
    [ObservableProperty] private QuickRunRow? _compareAfter;
    [ObservableProperty] private bool _hasResult;
    [ObservableProperty] private bool _hasComparison;
    [ObservableProperty] private string _labStatus = "";
    [ObservableProperty] private bool _networkConsent;
    [ObservableProperty] private int _stressMinutes = 5;

    // ---- 2.3: readability
    /// <summary>One sentence under the mode choice: what the selected mode does and how long it takes.</summary>
    public string ModeDescription => Loc.T("quick.mode.desc." + Mode);
    partial void OnModeChanged(string value) => OnPropertyChanged(nameof(ModeDescription));
    /// <summary>The detailed list of measurements is folded by default (the cards above give the essentials).</summary>
    [ObservableProperty] private bool _showAllMetrics;
    public string AllMetricsTitle => Loc.T(ShowAllMetrics ? "quick.metrics.hide" : "quick.metrics.show", Metrics.Count);
    partial void OnShowAllMetricsChanged(bool value) => OnPropertyChanged(nameof(AllMetricsTitle));
    [RelayCommand] private void ToggleAllMetrics() => ShowAllMetrics = !ShowAllMetrics;
    /// <summary>Temperatures recorded during the benchmark (max / average per component, coloured).</summary>
    public ObservableCollection<TempTile> Temps { get; } = new();
    [ObservableProperty] private bool _hasTemps;
    [ObservableProperty] private double[] _resultCpuTemps = Array.Empty<double>();
    [ObservableProperty] private double[] _resultGpuTemps = Array.Empty<double>();
    // Live values while a benchmark runs (from the one-second monitoring loop).
    [ObservableProperty] private double _liveCpuTemp = double.NaN;
    [ObservableProperty] private double _liveGpuTemp = double.NaN;
    [ObservableProperty] private double _liveCpuLoad = double.NaN;
    [ObservableProperty] private double _liveGpuLoad = double.NaN;
    [ObservableProperty] private double[] _liveCpuTemps = Array.Empty<double>();
    [ObservableProperty] private double[] _liveGpuTemps = Array.Empty<double>();
    [ObservableProperty] private double[] _liveCpuLoads = Array.Empty<double>();
    [ObservableProperty] private double[] _liveGpuLoads = Array.Empty<double>();
    public string LiveCpuLoadText => Loc.T("quick.live.loadValue", double.IsNaN(LiveCpuLoad) ? "—" : LiveCpuLoad.ToString("0", CultureInfo.CurrentCulture));
    public string LiveGpuLoadText => Loc.T("quick.live.loadValue", double.IsNaN(LiveGpuLoad) ? "—" : LiveGpuLoad.ToString("0", CultureInfo.CurrentCulture));
    partial void OnLiveCpuLoadChanged(double value) => OnPropertyChanged(nameof(LiveCpuLoadText));
    partial void OnLiveGpuLoadChanged(double value) => OnPropertyChanged(nameof(LiveGpuLoadText));
    /// <summary>The list of saved runs is folded under the history chart.</summary>
    [ObservableProperty] private bool _showHistoryList;
    public string HistoryListTitle => Loc.T(ShowHistoryList ? "quick.history.hide" : "quick.history.show", History.Count);
    partial void OnShowHistoryListChanged(bool value) => OnPropertyChanged(nameof(HistoryListTitle));
    [RelayCommand] private void ToggleHistoryList() => ShowHistoryList = !ShowHistoryList;
    [ObservableProperty] private string _liveCpuLevel = "";
    [ObservableProperty] private string _liveGpuLevel = "";
    private readonly List<double> _liveCpuT = new(), _liveGpuT = new(), _liveCpuL = new(), _liveGpuL = new();

    public QuickBenchViewModel(ShellViewModel shell) => _shell = shell;

    private void OnLiveSample(object? sender, MonitorSnapshot s) => ShellViewModel.Ui(() =>
    {
        static void Push(List<double> l, double v) { l.Add(v); if (l.Count > 300) l.RemoveAt(0); }
        Push(_liveCpuT, s.CpuTemp ?? double.NaN);
        Push(_liveGpuT, s.GpuTemp ?? double.NaN);
        Push(_liveCpuL, s.Cpu.TotalPercent is { } c ? c : double.NaN);
        Push(_liveGpuL, s.PrimaryGpu?.UtilizationPercent ?? double.NaN);
        LiveCpuTemp = s.CpuTemp ?? double.NaN;
        LiveGpuTemp = s.GpuTemp ?? double.NaN;
        LiveCpuLoad = s.Cpu.TotalPercent is { } c2 ? c2 : double.NaN;
        LiveGpuLoad = s.PrimaryGpu?.UtilizationPercent ?? double.NaN;
        LiveCpuLevel = Loc.T("temp.level." + TempScale.Level(LiveCpuTemp, gpu: false));
        LiveGpuLevel = Loc.T("temp.level." + TempScale.Level(LiveGpuTemp, gpu: true));
        LiveCpuTemps = _liveCpuT.ToArray(); LiveGpuTemps = _liveGpuT.ToArray();
        LiveCpuLoads = _liveCpuL.ToArray(); LiveGpuLoads = _liveGpuL.ToArray();
    });

    private void StartLive()
    {
        _liveCpuT.Clear(); _liveGpuT.Clear(); _liveCpuL.Clear(); _liveGpuL.Clear();
        LiveCpuTemps = LiveGpuTemps = LiveCpuLoads = LiveGpuLoads = Array.Empty<double>();
        LiveCpuTemp = LiveGpuTemp = LiveCpuLoad = LiveGpuLoad = double.NaN;
        _shell.Monitoring.Updated -= OnLiveSample;
        _shell.Monitoring.Updated += OnLiveSample;
    }

    private void StopLive() => _shell.Monitoring.Updated -= OnLiveSample;

    /// <summary>Raw unit → short id used for the plain-language unit texts.</summary>
    private static string UnitId(string unit) => unit switch
    {
        "u/s" => "ups", "passes/s" => "pps", "GB/s" => "gbs", "MB/s" => "mbs", "IOPS" => "iops", "µs" => "us", "ns" => "ns",
        "%" => "pct", "GFLOPS" => "gflops", "ms" => "ms", "Go" => "go", "°C" => "c", _ => "",
    };
    public static string FriendlyUnit(string unit) => UnitId(unit) is { Length: > 0 } id ? Loc.T("unit." + id) : unit;
    public static string UnitHelpText(string unit) => UnitId(unit) is { Length: > 0 } id ? Loc.T("unit." + id + ".what") : "";

    public void Load()
    {
        History.Clear();
        foreach (var r in _shell.Services.QuickBenches.LoadAll().Take(40)) History.Add(new QuickRunRow { Result = r });
        if (History.Count > 0 && !HasResult) Show(History[0].Result);
        if (History.Count >= 2 && CompareAfter == null) { CompareAfter = History[0]; CompareBefore = History[1]; }
        FillChartMetrics();
        BuildChart();
        OnPropertyChanged(nameof(HistoryListTitle));
        OnPropertyChanged(nameof(CanCompare));
    }

    private QuickBenchResult? _shown;

    /// <summary>Earlier benchmarks of this PC, oldest first (same machine signature when known).</summary>
    private List<QuickBenchResult> SameMachineRuns(QuickBenchResult r) =>
        History.Select(h => h.Result).Where(x => string.IsNullOrEmpty(r.MachineSignature) || string.IsNullOrEmpty(x.MachineSignature) || x.MachineSignature == r.MachineSignature)
               .OrderBy(x => x.StartedUtc).ToList();

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    private static string Num(double v) => v.ToString(Math.Abs(v) >= 100 ? "N0" : "N1", CultureInfo.CurrentCulture);

    private List<ChartBar> HistoryBars(string key, QuickBenchResult current)
    {
        var version = current.Get(key)?.Version ?? 1;
        var runs = SameMachineRuns(current).Where(x => x.Get(key) is { Measured: true } m && m.Version == version).TakeLast(12).ToList();
        if (runs.Count == 0) return new();
        var (strong, soft) = Palette.For(runs[^1].Get(key)!.Component.ToString());
        var values = runs.Select(x => x.Get(key)!.Median).ToList();
        var higher = runs[0].Get(key)!.HigherIsBetter;
        var max = values.Max(); var min = values.Min();
        return runs.Select((x, i) =>
        {
            var v = values[i];
            // Bar height = how good the run is: "lower is better" values are inverted so a taller bar is always better.
            var f = higher ? v / Math.Max(1e-9, max) : min / Math.Max(1e-9, v);
            var unit = x.Get(key)!.Unit;
            return new ChartBar
            {
                Label = x.StartedUtc.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture), Value = Num(v), Fraction = f,
                IsCurrent = x.Id == current.Id, Tip = $"{x.StartedUtc.ToLocalTime():g} · {x.Label}\n{Num(v)} {FriendlyUnit(unit)}",
                Fill = x.Id == current.Id ? strong : soft,
                Run = History.FirstOrDefault(h => h.Result.Id == x.Id),
            };
        }).ToList();
    }

    private void FillChartMetrics()
    {
        var keys = History.SelectMany(h => h.Result.Metrics.Where(m => m.Measured).Select(m => m.Key)).Distinct().ToList();
        if (ChartMetrics.Select(k => k.Key).SequenceEqual(keys)) return;
        ChartMetrics.Clear();
        foreach (var k in keys) ChartMetrics.Add(new(k, Loc.T("metric." + k)));
        if (!keys.Contains(ChartMetric) && keys.Count > 0) ChartMetric = keys[0];
    }

    partial void OnChartMetricChanged(string value) => BuildChart();

    private void BuildChart()
    {
        ChartBars.Clear();
        var current = _shown ?? History.FirstOrDefault()?.Result;
        if (current == null || string.IsNullOrEmpty(ChartMetric)) return;
        foreach (var b in HistoryBars(ChartMetric, current)) ChartBars.Add(b);
    }

    /// <summary>Click on a bar of the trend chart: show that benchmark.</summary>
    [RelayCommand]
    private void ShowRun(ChartBar? bar)
    {
        if (bar?.Run == null) return;
        Show(bar.Run.Result);
        BuildChart();
    }

    [RelayCommand] private static void ToggleRow(MetricRow? row) { if (row != null) row.IsExpanded = !row.IsExpanded; }
    [RelayCommand] private static void ToggleComparison(ComparisonRow? row) { if (row != null) row.IsExpanded = !row.IsExpanded; }

    private static readonly (BenchComponent c, string icon, string key)[] Headlines =
    {
        (BenchComponent.Cpu, "Icon.Chip", "cpu.multi"), (BenchComponent.Memory, "Icon.Ram", "mem.bandwidth"),
        (BenchComponent.Storage, "Icon.Disk", "disk.seqRead"), (BenchComponent.Gpu, "Icon.Gpu", "gpu.compute"), (BenchComponent.System, "Icon.Timer", "sys.wakeP99"),
    };

    private void BuildComponents(QuickBenchResult r)
    {
        Components.Clear();
        var previous = SameMachineRuns(r).LastOrDefault(x => x.StartedUtc < r.StartedUtc && x.Mode == r.Mode)
                       ?? SameMachineRuns(r).LastOrDefault(x => x.StartedUtc < r.StartedUtc);
        var cmp = previous != null ? QuickBenchComparer.Compare(previous, r) : null;
        foreach (var (c, icon, key) in Headlines)
        {
            var m = r.Get(key);
            if (m == null) continue;
            var mc = cmp?.Metrics.FirstOrDefault(x => x.Key == key);
            var trend = previous == null ? Loc.T("quick.summary.noPrevious")
                : mc == null ? Loc.T("quick.trend.NotComparable")
                : Loc.T("quick.trend." + mc.Verdict, mc.ImprovementPercent is { } p ? (p >= 0 ? "+" : "") + p.ToString("0.0", CultureInfo.CurrentCulture) + " %" : "");
            var (tint, soft) = Palette.For(c.ToString());
            Components.Add(new ComponentCard
            {
                ComponentKey = c.ToString(), Tint = tint, TintSoft = soft, UnitHelp = m.Measured ? UnitHelpText(m.Unit) : "",
                Icon = icon, Name = Capitalize(Loc.T("bench.component." + c)), What = Loc.T("bench.component." + c + ".what") + " " + Loc.T("metric." + key + ".what"),
                Headline = Loc.T("metric." + key),
                Value = m.Measured ? Num(m.Median) : "—", Unit = m.Measured ? FriendlyUnit(m.Unit) : Loc.T("quick.unavailable." + (m.UnavailableReason ?? "unknown")),
                Trend = trend,
                TrendKey = mc?.Verdict switch { ChangeVerdict.Improved => "Success", ChangeVerdict.Regressed => "Danger", ChangeVerdict.Inconclusive => "Warning", _ => "Neutral" },
                History = m.Measured ? HistoryBars(key, r) : new(),
            });
        }
    }

    partial void OnCompareBeforeChanged(QuickRunRow? value) => Compare();
    partial void OnCompareAfterChanged(QuickRunRow? value) => Compare();

    private static readonly string[] StepKeys = { "cpu.single", "cpu.multi", "cpu.sustained", "mem.bandwidth", "mem.latency", "disk", "gpu", "sys.wake", "stress.combined" };
    private static IEnumerable<string> StepKeysFor(string mode) => mode == "complete" ? StepKeys : StepKeys.Where(k => k != "stress.combined");

    [RelayCommand]
    private async Task Start()
    {
        if (Running) return;
        if (_shell.Diagnostic == null) { Dialogs.Info(Loc.T("quick.title"), Loc.T("quick.needDiagnostic")); return; }
        if (!Dialogs.Confirm(Loc.T("quick.confirm.title"), Loc.T("quick.confirm." + Mode), Loc.T("quick.start"), danger: Mode == "complete")) return;
        Running = true;
        StartLive();
        _cts = new CancellationTokenSource();
        Steps.Clear();
        foreach (var k in StepKeysFor(Mode)) Steps.Add(new StepItem { Key = k, Title = Loc.T("quick.step." + k) });
        Overall = 0;
        var label = string.IsNullOrWhiteSpace(Label) ? Loc.T("quick.defaultLabel", DateTime.Now.ToString("g")) : Label.Trim();
        var options = QuickBenchFactory.Options(_shell.Services, _shell.Monitoring, _shell.Diagnostic.Profile, Mode);
        var progress = new Progress<QuickBenchProgress>(p =>
        {
            Overall = p.OverallFraction;
            for (var i = 0; i < Steps.Count; i++)
            {
                var s = Steps[i];
                if (s.Key == p.StepKey) { s.State = p.StepFraction >= 1 ? "done" : "active"; s.Fraction = p.StepFraction; CurrentStep = s.Title; }
                else if (Array.IndexOf(StepKeys, s.Key) < Array.IndexOf(StepKeys, p.StepKey) && s.State != "done") { s.State = "done"; s.Fraction = 1; }
            }
        });
        try
        {
            var result = await Task.Run(() => new QuickBenchRunner(options).Run(label, progress, _cts.Token));
            result.MachineSignature = _shell.Diagnostic.Profile.Signature;
            result.GpuDriver = _shell.Diagnostic.Profile.PrimaryGpu?.DriverVersion;
            result.OsBuild = _shell.Diagnostic.Profile.Os.Build * 100000 + _shell.Diagnostic.Profile.Os.Ubr;
            result.ActiveTweakIds = _shell.Services.Journal.ChangeSets.Where(c => c.Status == ChangeSetStatus.Applied && c.TweakId != null).Select(c => c.TweakId!).Distinct().ToList();
            foreach (var s in Steps.Where(s => s.State != "done")) s.State = result.Cancelled ? "skipped" : "done";
            if (!result.Cancelled) { _shell.Services.QuickBenches.Save(result); _scoreStale = true; }
            Show(result);
            Load();
            if (History.Count >= 2) { CompareAfter = History[0]; CompareBefore = History[1]; }
            _shell.StatusText = Loc.T(result.Cancelled ? "quick.cancelled" : "quick.done");
            _shell.Games.OnEvaluationsRefreshed(_shell.Diagnostic);
        }
        catch (Exception ex)
        {
            Core.Log.Error("QuickBench", "Run failed", ex);
            Dialogs.Error(ex.Message);
        }
        finally { Running = false; CurrentStep = ""; StopLive(); }
    }

    [RelayCommand] private void Cancel() => _cts?.Cancel();

    /// <summary>From the results to the PC health page (class and condition scores use the latest benchmark).</summary>
    [RelayCommand] private void OpenHealth() => _shell.Navigate("health");

    /// <summary>Lets the automated UI tour run the benchmark through the same code path as the Start button.</summary>
    public Task RunFromTourAsync() => Start();

    public void Show(QuickBenchResult r)
    {
        _shown = r;
        Metrics.Clear();
        foreach (var m in r.Metrics.OrderBy(m => m.Component)) Metrics.Add(ToRow(m, HistoryBars(m.Key, r)));
        OnPropertyChanged(nameof(AllMetricsTitle));
        BuildComponents(r);
        var t = r.Thermals;
        Temps.Clear();
        void Tile(string key, double? v, bool gpu, IReadOnlyList<double>? series = null)
        {
            if (v is not { } x) return;
            Temps.Add(new TempTile { Name = Loc.T(key), Value = x, Level = Loc.T("temp.level." + TempScale.Level(x, gpu)), Series = series ?? Array.Empty<double>() });
        }
        Tile("quick.temps.cpuMax", t.CpuTempMaxC, false);
        Tile("quick.temps.cpuAvg", t.CpuTempAvgC, false);
        Tile("quick.temps.gpuMax", t.GpuTempMaxC, true);
        Tile("quick.temps.gpuAvg", t.GpuTempAvgC, true);
        HasTemps = Temps.Count > 0;
        ResultCpuTemps = t.CpuTempSeries?.Select(x => x ?? double.NaN).ToArray() ?? Array.Empty<double>();
        ResultGpuTemps = t.GpuTempSeries?.Select(x => x ?? double.NaN).ToArray() ?? Array.Empty<double>();
        ThermalText = t.Samples == 0 ? Loc.T("quick.thermal.none")
            : Loc.T("quick.thermal", Fmt(t.CpuTempMaxC, "0"), Fmt(t.GpuTempMaxC, "0"), Fmt(t.CpuClockAvgMhz, "0"), Fmt(t.CpuClockMinUnderLoadMhz, "0"), Fmt(t.PerformanceLimitMinPercent, "0"));
        ThrottleKey = r.Throttling.ToString();
        ThrottleText = Loc.T("throttle." + r.Throttling, r.ThrottlingDetail ?? "");
        StressText = r.Stress is not { } st ? ""
            : Loc.T(st.StopReason == "cpuTemp" ? "quick.stress.stopCpu" : st.StopReason == "gpuTemp" ? "quick.stress.stopGpu" : st.StopReason == "cancelled" ? "quick.stress.cancelled"
                    : st.Passed ? "quick.stress.pass" : "quick.stress.fail",
                    st.Seconds.ToString("0"), st.CpuErrors, st.GpuTested ? st.GpuErrors.ToString(CultureInfo.CurrentCulture) : Loc.T("quick.stress.noGpu"),
                    Fmt(st.CpuTempMaxC, "0"), Fmt(st.GpuTempMaxC, "0"))
              + (st.GpuDriverReset ? " " + Loc.T("quick.stress.driverReset") : "")
              + (st.SensorsAvailable ? "" : " " + Loc.T("quick.stress.noSensors"));
        StressKey = r.Stress is not { } s2 ? "Neutral" : s2.Passed ? "Success" : s2.StopReason == "cancelled" ? "Neutral" : "Warning";
        HasResult = true;
        _ = RefreshScoreAsync();
    }

    public static MetricRow ToRow(BenchMetric m, IReadOnlyList<ChartBar>? history = null)
    {
        var (lo, hi) = m.Ci95;
        var (tint, soft) = Palette.For(m.Component.ToString());
        return new MetricRow
        {
            ComponentKey = m.Component.ToString(), Tint = tint, TintSoft = soft, UnitHelp = UnitHelpText(m.Unit), HigherIsBetter = m.HigherIsBetter,
            Key = m.Key, Name = Loc.T("metric." + m.Key), Component = Capitalize(Loc.T("bench.component." + m.Component)), Unit = FriendlyUnit(m.Unit),
            What = Loc.Instance.Has("metric." + m.Key + ".what") ? Loc.T("metric." + m.Key + ".what") : "",
            Noise = Loc.T("quick.details.noise", m.NoiseFloorPercent.ToString("0.#", CultureInfo.CurrentCulture)),
            Measured = m.Measured, Samples = m.Measured ? m.Samples.ToList() : Array.Empty<double>(),
            Median = m.Measured ? m.Median : double.NaN, CiLow = lo, CiHigh = hi, History = history ?? Array.Empty<ChartBar>(),
            Value = m.Measured ? m.Median.ToString(m.Median >= 100 ? "N0" : "N1", CultureInfo.CurrentCulture) : "—",
            Spread = !m.Measured ? Loc.T("quick.unavailable." + (m.UnavailableReason ?? "unknown"))
                   : m.Samples.Count < 2 ? Loc.T("quick.singleSample")
                   : Loc.T("quick.spread", m.Samples.Count, m.CvPercent.ToString("0.0"), double.IsNaN(lo) ? "—" : lo.ToString("N1"), double.IsNaN(hi) ? "—" : hi.ToString("N1")),
            Note = m.HigherIsBetter ? Loc.T("quick.dir.higher") : Loc.T("quick.dir.lower"),
        };
    }

    private static string Fmt(double? v, string f) => v is { } x ? x.ToString(f, CultureInfo.CurrentCulture) : "—";

    private void Compare()
    {
        Comparison.Clear();
        HasComparison = false;
        if (CompareBefore == null || CompareAfter == null || ReferenceEquals(CompareBefore, CompareAfter)) return;
        var cmp = QuickBenchComparer.Compare(CompareBefore.Result, CompareAfter.Result);
        _lastComparison = cmp;
        foreach (var m in cmp.Metrics.OrderBy(x => x.Component))
        {
            var unit = FriendlyUnit(m.Unit);
            var (strongBrush, softBrush) = Palette.For(m.Component.ToString());
            var higher = CompareAfter.Result.Get(m.Key)?.HigherIsBetter ?? CompareBefore.Result.Get(m.Key)?.HigherIsBetter ?? true;
            double bf = 0, af = 0; // not comparable: empty bars
            if (m.Before is { } bv && m.After is { } av && bv > 0 && av > 0)
            {
                // Taller bar = better, also for "lower is better" values.
                if (higher) { var mx = Math.Max(bv, av); bf = bv / mx; af = av / mx; }
                else { var mn = Math.Min(bv, av); bf = mn / bv; af = mn / av; }
            }
            Comparison.Add(new ComparisonRow
            {
                BeforeFraction = bf, AfterFraction = af, BeforeBrush = softBrush, AfterBrush = strongBrush,
                What = Loc.Instance.Has("metric." + m.Key + ".what") ? Loc.T("metric." + m.Key + ".what") : "",
                Direction = higher ? Loc.T("quick.dir.higher") : Loc.T("quick.dir.lower"),
                Noise = Loc.T("quick.details.noise", m.NoiseFloorPercent.ToString("0.#", CultureInfo.CurrentCulture)),
                Name = Loc.T("metric." + m.Key),
                Before = m.Before is { } b ? b.ToString("N1") + " " + unit : "—",
                After = m.After is { } a ? a.ToString("N1") + " " + unit : "—",
                Absolute = m.AbsoluteChange is { } d ? (d >= 0 ? "+" : "") + d.ToString("N1") : "—",
                Percent = m.ImprovementPercent is { } p ? (p >= 0 ? "+" : "") + p.ToString("0.0") + " %" : "—",
                Verdict = Loc.T("verdict." + m.Verdict, m.NoiseFloorPercent.ToString("0.#")),
                VerdictKey = m.Verdict switch { ChangeVerdict.Improved => "Success", ChangeVerdict.Regressed => "Danger", ChangeVerdict.Inconclusive => "Warning", _ => "Neutral" },
                Confidence = m.Verdict == ChangeVerdict.NotComparable ? "" : Loc.T("confidence.level." + m.Confidence),
            });
        }
        ComparisonSummary = Loc.T("quick.compare.summary", cmp.Metrics.Count(x => x.Verdict == ChangeVerdict.Improved),
            cmp.Metrics.Count(x => x.Verdict == ChangeVerdict.Regressed), cmp.Metrics.Count(x => x.Verdict == ChangeVerdict.WithinNoise));
        IndexValue = cmp.IndexAfterRelativeToBefore ?? double.NaN;
        IndexText = cmp.IndexAfterRelativeToBefore is { } idx ? Loc.T("quick.index", idx.ToString("0.0")) : Loc.T("quick.indexNone");
        ComparisonTitle = Loc.T("quick.compareTitle", CompareBefore.Title, CompareAfter.Title)
            + (cmp.CpuTempDeltaC is { } dc ? " · " + Loc.T("quick.tempDelta", (dc >= 0 ? "+" : "") + dc.ToString("0.#")) : "");
        // Regression after an update: say when the driver or Windows changed between the two runs.
        var rb = CompareBefore.Result; var ra = CompareAfter.Result;
        if (rb.GpuDriver != null && ra.GpuDriver != null && rb.GpuDriver != ra.GpuDriver) ComparisonTitle += " · " + Loc.T("quick.driverChanged", rb.GpuDriver, ra.GpuDriver);
        if (rb.OsBuild != null && ra.OsBuild != null && rb.OsBuild != ra.OsBuild) ComparisonTitle += " · " + Loc.T("quick.osChanged");
        HasComparison = true;
    }

    private QuickBenchComparison? _lastComparison;

    /// <summary>Shareable HTML of the displayed comparison (no machine name, no serial number).</summary>
    [RelayCommand]
    private void ExportComparison()
    {
        if (_lastComparison == null || CompareBefore == null || CompareAfter == null) return;
        var name = $"FrameCore-comparaison-{DateTime.Now:yyyyMMdd-HHmm}.html";
        string path;
        if (Dialogs.Headless) path = Path.Combine(Core.AppPaths.Reports, name);
        else
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name, Filter = "HTML|*.html", InitialDirectory = Core.AppPaths.Reports };
            if (dlg.ShowDialog() != true) return;
            path = dlg.FileName;
        }
        ExportComparisonTo(path);
        Dialogs.OpenUri(path);
    }

    public bool ExportComparisonTo(string path)
    {
        if (_lastComparison == null || CompareBefore == null || CompareAfter == null) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Services.ReportService.BuildComparisonHtml(_lastComparison, CompareBefore.Title, CompareAfter.Title));
        _shell.StatusText = Loc.T("settings.report.saved", path);
        return true;
    }

    [RelayCommand]
    private void DeleteRun(QuickRunRow? row)
    {
        if (row == null || !Dialogs.Confirm(Loc.T("quick.delete.title"), row.Title, Loc.T("common.delete"), true)) return;
        _shell.Services.QuickBenches.Delete(row.Result);
        History.Remove(row);
        if (ReferenceEquals(CompareBefore, row)) CompareBefore = null;
        if (ReferenceEquals(CompareAfter, row)) CompareAfter = null;
    }

    // ------------------------------------------------------------------ Benchmark lab
    [RelayCommand]
    private async Task Lab(string? test)
    {
        if (Running || test == null) return;
        if (_shell.Diagnostic == null) { Dialogs.Info(Loc.T("lab.title"), Loc.T("quick.needDiagnostic")); return; }
        if (test == "stress" && !Dialogs.Confirm(Loc.T("lab.stress.title"), Loc.T("lab.stress.confirm", StressMinutes), Loc.T("quick.start"), true)) return;
        if (test == "internet" && !NetworkConsent) { Dialogs.Info(Loc.T("lab.net.title"), Loc.T("lab.net.needConsent")); return; }
        Running = true;
        _cts = new CancellationTokenSource();
        LabResults.Clear();
        LabStatus = Loc.T("lab.running." + test);
        var ct = _cts.Token;
        try
        {
            var profile = _shell.Diagnostic.Profile;
            switch (test)
            {
                case "cpu": case "memory": case "storage": case "gpu": case "system":
                {
                    var comp = Enum.Parse<BenchComponent>(test, ignoreCase: true);
                    var opts = QuickBenchFactory.Options(_shell.Services, _shell.Monitoring, profile, "standard", new() { comp });
                    var r = await Task.Run(() => new QuickBenchRunner(opts).Run("lab-" + test, null, ct));
                    foreach (var m in r.Metrics) LabResults.Add(ToRow(m));
                    if (comp == BenchComponent.Cpu) LabStatus = Loc.T("throttle." + r.Throttling, r.ThrottlingDetail ?? "");
                    else LabStatus = Loc.T("lab.done");
                    if (comp == BenchComponent.Gpu && profile.PrimaryGpu?.DedicatedVramBytes is > 0 and var vram)
                        LabResults.Add(new MetricRow { Tint = Palette.Gpu, Name = Loc.T("lab.vramCapacity"), Component = Loc.T("bench.component.Gpu"), Value = (vram / 1073741824.0).ToString("0.#"), Unit = "Go" });
                    break;
                }
                case "inference":
                {
                    var single = await Task.Run(() => InferenceProxy.Gflops(TimeSpan.FromSeconds(6), 1, ct));
                    var multi = await Task.Run(() => InferenceProxy.Gflops(TimeSpan.FromSeconds(8), Environment.ProcessorCount, ct));
                    LabResults.Add(new MetricRow { Tint = Palette.Cpu, Name = Loc.T("lab.inference.single"), Component = Loc.T("bench.component.Cpu"), Value = single.ToString("N1"), Unit = "GFLOPS" });
                    LabResults.Add(new MetricRow { Tint = Palette.Cpu, Name = Loc.T("lab.inference.multi"), Component = Loc.T("bench.component.Cpu"), Value = multi.ToString("N1"), Unit = "GFLOPS" });
                    LabStatus = Loc.T("lab.inference.note");
                    break;
                }
                case "lan": case "internet":
                {
                    var target = test == "lan" ? profile.Network.FirstOrDefault(n => n.IsUp && n.Gateway != null)?.Gateway : "1.1.1.1";
                    if (target == null) { LabStatus = Loc.T("lab.net.noGateway"); break; }
                    var p = await NetworkManager.LatencyTester.PingAsync(target, 50, 100, ct);
                    LabResults.Add(new MetricRow { Tint = Palette.Network, Name = Loc.T("lab.net.avg"), Component = target, Value = Fmt(p.AvgMs, "0.0"), Unit = "ms" });
                    LabResults.Add(new MetricRow { Tint = Palette.Network, Name = Loc.T("lab.net.jitter"), Component = target, Value = Fmt(p.JitterMs, "0.0"), Unit = "ms" });
                    LabResults.Add(new MetricRow { Tint = Palette.Network, Name = Loc.T("lab.net.max"), Component = target, Value = Fmt(p.MaxMs, "0.0"), Unit = "ms" });
                    LabResults.Add(new MetricRow { Tint = Palette.Network, Name = Loc.T("lab.net.loss"), Component = target, Value = p.LossPercent.ToString("0.#"), Unit = "%" });
                    LabStatus = Loc.T("lab.net.note");
                    break;
                }
                case "stress":
                    await RunCombinedStress(profile, ct);
                    break;
            }
        }
        catch (OperationCanceledException) { LabStatus = Loc.T("lab.cancelled"); }
        catch (Exception ex) { Core.Log.Error("Lab", test, ex); LabStatus = Loc.T("lab.failed", ex.Message); }
        finally { Running = false; }
    }

    /// <summary>CPU + GPU load together, watched every second; stops immediately above the safety thresholds.</summary>
    private async Task RunCombinedStress(Core.Hardware.MachineProfile profile, CancellationToken outer)
    {
        const double cpuLimit = 95, gpuLimit = 90;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var sensorsAvailable = _shell.Monitoring.Last?.CpuTemp != null || _shell.Monitoring.Last?.GpuTemp != null;
        var minutes = sensorsAvailable ? StressMinutes : Math.Min(StressMinutes, 2);
        var duration = TimeSpan.FromMinutes(minutes);
        var gpu = profile.PrimaryGpu;
        var cpuTask = Task.Run(() => CpuStressTest.Run(duration, Math.Max(1, Environment.ProcessorCount - 1), null, stop.Token));
        Task<GpuStabilityResult?> gpuTask = gpu is { IsSoftware: false }
            ? Task.Run<GpuStabilityResult?>(() => new D3D11StabilityTester(gpu.Luid, () => _shell.Monitoring.Last?.GpuTemp).Run(duration, stop.Token))
            : Task.FromResult<GpuStabilityResult?>(null);
        double maxCpu = double.NaN, maxGpu = double.NaN;
        string? abortReason = null;
        var start = DateTime.UtcNow;
        while (!cpuTask.IsCompleted || !gpuTask.IsCompleted)
        {
            await Task.Delay(1000);
            var s = _shell.Monitoring.Last;
            if (s?.CpuTemp is { } ct2) maxCpu = double.IsNaN(maxCpu) ? ct2 : Math.Max(maxCpu, ct2);
            if (s?.GpuTemp is { } gt) maxGpu = double.IsNaN(maxGpu) ? gt : Math.Max(maxGpu, gt);
            LabStatus = Loc.T("lab.stress.progress", (int)(DateTime.UtcNow - start).TotalSeconds, (int)duration.TotalSeconds, Fmt(s?.CpuTemp, "0"), Fmt(s?.GpuTemp, "0"));
            if (s?.CpuTemp >= cpuLimit) abortReason ??= Loc.T("lab.stress.abortCpu", cpuLimit);
            if (s?.GpuTemp >= gpuLimit) abortReason ??= Loc.T("lab.stress.abortGpu", gpuLimit);
            if (abortReason != null) stop.Cancel();
        }
        var cpu = await cpuTask;
        var g = await gpuTask;
        LabResults.Add(new MetricRow { Tint = Palette.Cpu, Name = Loc.T("lab.stress.cpuErrors"), Component = Loc.T("bench.component.Cpu"), Value = cpu.Errors.ToString(), Unit = "" });
        if (g != null) LabResults.Add(new MetricRow { Tint = Palette.Gpu, Name = Loc.T("lab.stress.gpuErrors"), Component = Loc.T("bench.component.Gpu"), Value = (g.ComputeErrors + g.MemoryErrors).ToString(), Unit = "" });
        LabResults.Add(new MetricRow { Tint = Palette.Cpu, Name = Loc.T("lab.stress.maxCpu"), Component = Loc.T("bench.component.Cpu"), Value = double.IsNaN(maxCpu) ? "—" : maxCpu.ToString("0"), Unit = "°C" });
        LabResults.Add(new MetricRow { Tint = Palette.Gpu, Name = Loc.T("lab.stress.maxGpu"), Component = Loc.T("bench.component.Gpu"), Value = double.IsNaN(maxGpu) ? "—" : maxGpu.ToString("0"), Unit = "°C" });
        var passed = cpu.Errors == 0 && (g == null || g.Passed) && abortReason == null && !outer.IsCancellationRequested;
        LabStatus = abortReason ?? (outer.IsCancellationRequested ? Loc.T("lab.cancelled") : Loc.T(passed ? "lab.stress.pass" : "lab.stress.fail"))
                  + (sensorsAvailable ? "" : " " + Loc.T("lab.stress.noSensors"));
    }
}
