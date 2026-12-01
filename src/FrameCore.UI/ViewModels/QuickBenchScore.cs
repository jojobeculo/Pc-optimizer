using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FrameCore.Core.Localization;

namespace FrameCore.UI.ViewModels;

/// <summary>One bar of the simple score: a component out of 100 in its colour.</summary>
public sealed record ScoreBar(string Name, double Value, string ValueText, double Fraction, System.Windows.Media.Brush Brush);

/// <summary>Expected FPS in a well-known game, from FrameCore's estimates for this PC.</summary>
public sealed record GameFps(string Name, string Fps, string Settings);

/// <summary>
/// The benchmark result in plain words (2.4), for someone who just wants to know if the PC holds up: one score out of 100,
/// a rank (Bronze → Diamond), what it means in games, a bar per component and the PC's form. The numbers come from the
/// same measurements as the technical details, which stay one click away.
/// </summary>
public sealed partial class QuickBenchViewModel
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PcScoreFraction))] private double _pcScore = double.NaN;
    public double PcScoreFraction => PcScore / 100;
    [ObservableProperty] private string _pcScoreText = "—";
    [ObservableProperty] private string _pcTier = "";
    [ObservableProperty] private string _pcTierColor = "#8A8178";
    [ObservableProperty] private string _pcTierSentence = "";
    [ObservableProperty] private string _pcForm = "";
    [ObservableProperty] private string _pcFormKey = "Neutral";
    [ObservableProperty] private bool _showBenchDetails;
    public ObservableCollection<ScoreBar> PcBars { get; } = new();
    public ObservableCollection<GameFps> PcGames { get; } = new();
    /// <summary>A new benchmark changes the scores: the health page is read again.</summary>
    private bool _scoreStale = true;

    private static readonly string[] Popular = ["Fortnite", "Grand Theft Auto V", "Counter-Strike 2", "Valorant", "Minecraft", "EA SPORTS FC 26", "Forza Horizon 5", "Cyberpunk 2077", "Call of Duty", "Apex Legends"];

    /// <summary>Fills the simple score from the PC health page (refreshed after each benchmark) and the game estimates.</summary>
    public async Task RefreshScoreAsync()
    {
        var h = _shell.HealthPage;
        if (_scoreStale || h.Scores.Count == 0)
        {
            _scoreStale = false;
            try { await h.RefreshAsync(); } catch { }
        }
        for (var i = 0; i < 200 && h.Loading; i++) await Task.Delay(100);
        PcScore = h.PowerScore;
        PcScoreText = double.IsNaN(h.PowerScore) ? "—" : h.PowerScore.ToString("0", CultureInfo.CurrentCulture);
        var tier = double.IsNaN(h.PowerScore) ? "unknown" : h.PowerScore < 30 ? "bronze" : h.PowerScore < 50 ? "silver" : h.PowerScore < 70 ? "gold" : h.PowerScore < 85 ? "platinum" : "diamond";
        PcTier = Loc.T("score.tier." + tier);
        PcTierColor = tier switch { "bronze" => "#B86B32", "silver" => "#8C96A3", "gold" => "#D9A400", "platinum" => "#2BB3A8", "diamond" => "#5B7CFA", _ => "#8A8178" };
        PcTierSentence = Loc.T("score.sentence." + tier);
        PcFormKey = h.HealthKey;
        PcForm = Loc.T("score.form." + h.HealthKey);
        PcBars.Clear();
        foreach (var c in h.Scores.Where(c => c.Key is "Cpu" or "Gpu" or "Memory" or "Storage"))
        {
            // Processor and graphics card: their class among known models. Memory and storage: their condition.
            var v = c.HasRank ? c.RankFraction * 100 : c.Key is "Memory" or "Storage" ? c.Health : double.NaN;
            PcBars.Add(new ScoreBar(c.Name, v, double.IsNaN(v) ? "—" : v.ToString("0", CultureInfo.CurrentCulture), double.IsNaN(v) ? 0 : v / 100, c.Tint));
        }
        PcGames.Clear();
        var rows = _shell.Games.Rows.Where(r => !double.IsNaN(r.FpsValue)).ToList();
        var installed = _shell.GameCenter.Library.Select(g => g.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows.OrderByDescending(r => installed.Contains(r.Name)).ThenBy(r => Array.FindIndex(Popular, p => r.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is var k && k >= 0 ? k : 99).Take(4))
            PcGames.Add(new GameFps(r.Name, Loc.T("score.fps", r.FpsText), r.SettingsText));
    }
}
