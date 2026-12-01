using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.BenchmarkManager.Detective;
using FrameCore.Core;
using FrameCore.Core.Localization;
using FrameCore.StorageManager;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;

namespace FrameCore.UI.ViewModels;

/// <summary>Card of one component on the health summary.</summary>
public sealed partial class ScoreCard : ObservableObject
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Model { get; init; } = "";
    public string Icon { get; init; } = "Icon.Chip";
    public System.Windows.Media.Brush Tint { get; init; } = Palette.Neutral;
    public System.Windows.Media.Brush TintSoft { get; init; } = Palette.NeutralSoft;
    public double Health { get; init; }
    public double HealthFraction => Health / 100;
    public string HealthKey { get; init; } = "Success";
    public string HealthText { get; init; } = "";
    public string RankText { get; init; } = "";
    /// <summary>Processor or graphics card missing from FrameCore's table: said plainly instead of an empty space.</summary>
    public string UnrankedText { get; init; } = "";
    public bool HasRank { get; init; }
    public double RankFraction { get; init; }
    public string TierText { get; init; } = "";
    public IReadOnlyList<ScoreCheck> Checks { get; init; } = Array.Empty<ScoreCheck>();
    [ObservableProperty] private bool _showChecks;
}

/// <summary>"PC health" page (2.3): overall scores, problems journal, storage health, light security check, upgrade advice.</summary>
public sealed partial class HealthViewModel : ObservableObject, IPageActivated
{
    private readonly ShellViewModel _shell;
    private List<StabilityEvent> _events = new();
    private List<NvmeLink> _links = new();
    private bool _loaded;
    private FrameCore.BenchmarkManager.QuickBench.QuickBenchResult? _bench;
    public bool Loaded => _loaded;

    public HealthViewModel(ShellViewModel shell) => _shell = shell;

    /// <summary>summary | problems | storage | security | upgrade</summary>
    [ObservableProperty] private string _section = "summary";
    public string SectionDescription => Loc.T("health.tab." + Section + ".desc");
    partial void OnSectionChanged(string value) => OnPropertyChanged(nameof(SectionDescription));

    [ObservableProperty] private bool _loading;
    [ObservableProperty] private string _status = "";

    // ---- summary
    public ObservableCollection<ScoreCard> Scores { get; } = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PowerFraction)), NotifyPropertyChangedFor(nameof(HasPower))] private double _powerScore = double.NaN;
    public bool HasPower => !double.IsNaN(PowerScore);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HealthFraction))] private double _healthScore = double.NaN;
    public double PowerFraction => PowerScore / 100;
    public double HealthFraction => HealthScore / 100;
    [ObservableProperty] private string _powerText = "";
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private string _healthKey = "Neutral";
    [ObservableProperty] private string _summaryLine = "";

    // ---- problems
    public ObservableCollection<ProblemItem> Problems { get; } = new();
    public bool NoProblems => Problems.Count == 0;
    [ObservableProperty] private int _problemDays = 30;
    [ObservableProperty] private string _problemsSummary = "";
    partial void OnProblemDaysChanged(int value) => BuildProblems();

    // ---- storage
    public ObservableCollection<DiskHealth> Disks { get; } = new();

    // ---- security
    public ObservableCollection<SecurityItem> Security { get; } = new();
    [ObservableProperty] private string _securitySummary = "";

    // ---- upgrade
    public ObservableCollection<UpgradeAdvice> Upgrades { get; } = new();

    public void OnActivated()
    {
        if (!_loaded) _ = RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (Loading) return;
        var d = _shell.Diagnostic;
        if (d == null) { Status = Loc.T("quick.needDiagnostic"); return; }
        Loading = true;
        Status = Loc.T("health.loading");
        try
        {
            var startup = await Task.Run(async () => { await d.StartupTask; return d.Startup.ToList(); });
            var (events, links, security, bench) = await Task.Run(() =>
            {
                var ev = StabilityScanner.Read(TimeSpan.FromDays(90));
                var ln = NvmeLinkReader.Read();
                var sec = SecurityScanner.Scan(startup);
                var b = _shell.Services.QuickBenches.LoadAll().FirstOrDefault(r => !r.Cancelled && r.Mode != "lab");
                return (ev, ln, sec, b);
            });
            _events = events; _links = links; _bench = bench;
            var incidents = IncidentRecorder.Load();
            var lib = _shell.Services.Games;

            // Summary
            var score = PcHealthService.Score(d.Profile, lib, bench, events, incidents, links);
            Scores.Clear();
            foreach (var c in score.Components)
            {
                var (tint, soft) = Palette.For(c.Key);
                Scores.Add(new ScoreCard
                {
                    Key = c.Key, Model = c.Model, Name = Loc.T("health.comp." + c.Key), Icon = c.Key switch { "Cpu" => "Icon.Chip", "Gpu" => "Icon.Gpu", "Memory" => "Icon.Ram", "Storage" => "Icon.Disk", _ => "Icon.Shield" },
                    Tint = tint, TintSoft = soft, Health = c.Health, HealthKey = Level(c.Health), HealthText = Loc.T("health.level." + Level(c.Health)),
                    HasRank = c.Rank != null,
                    RankFraction = (c.Rank ?? 0) / 100.0,
                    RankText = c.Rank is { } r ? (c.RankOf > 0 ? Loc.T("health.rank.of", r, c.RankOf) : Loc.T("health.rank.simple", r)) : "",
                    UnrankedText = c.Rank == null && c.Key is "Cpu" or "Gpu" ? Loc.T("health.rank.unknown") : "",
                    TierText = Loc.T("health.tier." + c.Tier),
                    Checks = c.Checks,
                });
            }
            PowerScore = score.Power ?? double.NaN;
            HealthScore = score.Health;
            HealthKey = Level(score.Health);
            PowerText = score.Power is { } pw ? Loc.T("health.power.text", pw) : Loc.T("health.power.unknown");
            HealthText = Loc.T("health.health.text." + HealthKey);
            var weakest = score.Components.OrderBy(c => c.Health).First();
            SummaryLine = weakest.Health >= 90 ? Loc.T("health.summary.good") : Loc.T("health.summary.weak", Loc.T("health.comp." + weakest.Key), weakest.Checks.FirstOrDefault(x => !x.Ok)?.Text ?? "");

            BuildProblems();

            Disks.Clear();
            foreach (var disk in PcHealthService.Disks(d.Profile, links, _shell.Monitoring.Last?.Sensors, bench)) Disks.Add(disk);

            Security.Clear();
            foreach (var s in security) Security.Add(s);
            var bad = security.Count(s => s.Level == "Danger"); var warn = security.Count(s => s.Level == "Warning");
            SecuritySummary = bad + warn == 0 ? Loc.T("security.summary.ok") : Loc.T("security.summary.issues", bad, warn);

            Upgrades.Clear();
            foreach (var u in PcHealthService.Upgrades(d.Profile, lib, score, events, incidents, links, bench)) Upgrades.Add(u);

            _loaded = true;
            Status = Loc.T("health.updated", DateTime.Now.ToString("t", CultureInfo.CurrentCulture));
        }
        catch (Exception ex)
        {
            Log.Error("Health", "refresh failed", ex);
            Status = Loc.T("health.failed", ex.Message);
        }
        finally { Loading = false; }
    }

    /// <summary>Illustrated PDF report of this page (and the latest benchmark).</summary>
    [RelayCommand]
    private async Task ExportPdf()
    {
        if (!_loaded) await RefreshAsync();
        if (_shell.Diagnostic == null || !_loaded) return;
        var name = $"FrameCore-rapport-{DateTime.Now:yyyyMMdd-HHmm}.pdf";
        string path;
        if (Dialogs.Headless) path = Path.Combine(AppPaths.Reports, name);
        else
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = name, Filter = "PDF|*.pdf", InitialDirectory = AppPaths.Reports };
            if (dlg.ShowDialog() != true) return;
            path = dlg.FileName;
        }
        var written = await ExportPdfToAsync(path);
        if (written != null && !Dialogs.Headless) Dialogs.OpenUri(written);
    }

    /// <summary>Writes the report (PDF, or HTML when Edge is not available); returns the file written.</summary>
    public async Task<string?> ExportPdfToAsync(string path)
    {
        if (_shell.Diagnostic == null) return null;
        Status = Loc.T("pdf.working");
        try
        {
            var written = await PdfReportService.ExportAsync(path, _shell.Diagnostic.Profile, this, _bench);
            Status = Loc.T(written.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "pdf.done" : "pdf.htmlOnly", written);
            _shell.StatusText = Status;
            return written;
        }
        catch (Exception ex)
        {
            Log.Error("Health", "PDF export failed", ex);
            Status = Loc.T("health.failed", ex.Message);
            return null;
        }
    }

    private static string Level(double score) => score >= 85 ? "Success" : score >= 60 ? "Warning" : "Danger";

    private void BuildProblems()
    {
        Problems.Clear();
        foreach (var p in PcHealthService.Problems(_events, IncidentRecorder.Load(), ProblemDays)) Problems.Add(p);
        var danger = Problems.Count(p => p.Level == "Danger");
        ProblemsSummary = Problems.Count == 0 ? Loc.T("problems.none", ProblemDays) : Loc.T("problems.summary", Problems.Sum(p => p.Count), ProblemDays, danger);
        OnPropertyChanged(nameof(NoProblems));
    }

    [RelayCommand]
    private void Act(string? actionId)
    {
        if (string.IsNullOrEmpty(actionId)) return;
        if (actionId == "run:mdsched") { Dialogs.OpenUri(Path.Combine(Environment.SystemDirectory, "mdsched.exe")); return; }
        if (actionId.StartsWith("health:", StringComparison.Ordinal)) { Section = actionId[7..]; return; }
        if (actionId.StartsWith("open:", StringComparison.Ordinal)) { Dialogs.OpenUri(actionId[5..]); return; }
        if (actionId.StartsWith("nav:", StringComparison.Ordinal)) _shell.Navigate(actionId[4..]);
    }

    [RelayCommand]
    private void ShowFile(SecurityItem? item)
    {
        if (item?.FilePath is not { } path || !File.Exists(path)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Health", ex.Message); }
    }

    /// <summary>Opens VirusTotal on the file's SHA-256: only the fingerprint is in the address, the file is never sent.</summary>
    [RelayCommand]
    private void CheckOnline(SecurityItem? item)
    {
        if (item?.FilePath is not { } path || !File.Exists(path)) return;
        try { Dialogs.OpenUri("https://www.virustotal.com/gui/file/" + Core.Platform.Authenticode.Sha256(path).ToLowerInvariant()); }
        catch (Exception ex) { Log.Warn("Health", ex.Message); }
    }
}
