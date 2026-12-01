using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FrameCore.BenchmarkManager.Games;
using FrameCore.Core;
using FrameCore.Core.Localization;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.ViewModels;

namespace FrameCore.UI.Services;

/// <summary>A game session FrameCore saw (kept on this PC only).</summary>
public sealed class GameSession
{
    public string Name { get; set; } = "";
    public string? Launcher { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public double AvgCpu { get; set; }
    public double AvgGpu { get; set; }
    public double? MaxCpuTemp { get; set; }
    public double? MaxGpuTemp { get; set; }
    public double PeakMemoryMb { get; set; }
    public TimeSpan Duration => EndUtc - StartUtc;
}

/// <summary>The game being played right now (the top bar chip, the dashboard's big card).</summary>
public sealed partial class NowPlayingState : ObservableObject
{
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _launcher = "";
    [ObservableProperty] private string _duration = "";
    [ObservableProperty] private double _cpu;
    [ObservableProperty] private double _gpu;
    [ObservableProperty] private string _memory = "";
    [ObservableProperty] private string _vram = "";
    public int Pid { get; set; }
    public DateTime StartedUtc { get; set; }
}

/// <summary>One line of the dashboard's game library.</summary>
public sealed class GameCard
{
    public InstalledGame Game { get; init; } = null!;
    public string Name => Game.Name;
    public string Launcher => Game.Launcher;
    public string LastPlayed { get; init; } = "";
    public string Playtime { get; init; } = "";
    public bool CanLaunch => Game.LaunchUri != null;
    /// <summary>Colour of the launcher badge.</summary>
    public string LauncherColor => Game.Launcher switch
    {
        "Steam" => "#1B6FB8", "Epic Games" => "#4A4A4A", "Xbox" => "#107C10", "GOG" => "#86328A", "Ubisoft" => "#0070FF",
        "EA" => "#E4002B", "Riot" => "#D13639", "Rockstar" => "#C79A00", _ => "#8A8178",
    };
}

/// <summary>
/// Gaming control centre: the games installed through every launcher, the game being played right now (found among
/// the running programs, with what it uses), and the sessions FrameCore saw. Nothing leaves the PC.
/// </summary>
public sealed partial class GameCenterService : ObservableObject
{
    private readonly ShellViewModel _shell;
    private List<InstalledGame> _library = new();
    private List<GameSession> _sessions = new();
    private DateTime _scannedAt;
    private int _scanning;
    // Running session statistics.
    private double _cpuSum, _gpuSum; private int _n; private double? _maxCpuT, _maxGpuT; private double _peakMb;
    private string? _currentLauncher;

    public NowPlayingState Now { get; } = new();
    public ObservableCollection<GameCard> Recent { get; } = new();
    [ObservableProperty] private int _installedCount;
    [ObservableProperty] private string _libraryText = "";

    private static string SessionsFile => Path.Combine(AppPaths.Root, "game-sessions.json");

    public GameCenterService(ShellViewModel shell)
    {
        _shell = shell;
        try { if (File.Exists(SessionsFile)) _sessions = Json.Read<List<GameSession>>(SessionsFile) ?? new(); } catch { }
        shell.Activity.Updated += (_, _) => OnActivity();
        Loc.Instance.LanguageChanged += (_, _) => ShellViewModel.Ui(Publish);
    }

    public IReadOnlyList<InstalledGame> Library => _library;
    public IReadOnlyList<GameSession> Sessions => _sessions;

    public void ScanInBackground()
    {
        if (Interlocked.Exchange(ref _scanning, 1) == 1) return;
        Task.Run(() =>
        {
            try { _library = InstalledGames.Scan(_shell.Services.Registry); _scannedAt = DateTime.UtcNow; }
            catch (Exception ex) { Log.Warn("GameCenter", ex.Message); }
            finally { Interlocked.Exchange(ref _scanning, 0); }
            ShellViewModel.Ui(Publish);
        });
    }

    private void Publish()
    {
        InstalledCount = _library.Count;
        LibraryText = _library.Count == 0 ? Loc.T("games.center.none")
            : Loc.T("games.center.count", _library.Count, string.Join(", ", _library.GroupBy(g => g.Launcher).OrderByDescending(g => g.Count()).Select(g => g.Key)));
        Recent.Clear();
        foreach (var g in _library.Select(g => (Game: g, Last: LastPlayed(g))).OrderByDescending(x => x.Last ?? DateTime.MinValue).ThenBy(x => x.Game.Name).Take(8))
            Recent.Add(new GameCard
            {
                Game = g.Game,
                LastPlayed = g.Last is { } t ? Ago(t) : Loc.T("games.center.neverSeen"),
                Playtime = g.Game.PlaytimeHours is { } h && h >= 0.1 ? Loc.T("games.center.hours", h.ToString(h < 10 ? "0.#" : "0", CultureInfo.CurrentCulture)) : "",
            });
    }

    /// <summary>Last time played: the launcher's own date, or the last session FrameCore saw, whichever is newer.</summary>
    private DateTime? LastPlayed(InstalledGame g)
    {
        var seen = _sessions.Where(s => string.Equals(s.Name, g.Name, StringComparison.OrdinalIgnoreCase)).Select(s => (DateTime?)s.EndUtc).DefaultIfEmpty(null).Max();
        return seen > g.LastPlayedUtc || g.LastPlayedUtc == null ? seen : g.LastPlayedUtc;
    }

    public static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 60 ? Loc.T("ago.minutes", Math.Max(1, (int)d.TotalMinutes))
             : d.TotalHours < 24 ? Loc.T("ago.hours", (int)d.TotalHours)
             : d.TotalDays < 2 ? Loc.T("ago.yesterday")
             : d.TotalDays < 30 ? Loc.T("ago.days", (int)d.TotalDays)
             : utc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }

    public static string Span(TimeSpan t) => t.TotalMinutes < 1 ? Loc.T("span.lessMinute")
        : t.TotalHours < 1 ? Loc.T("span.minutes", (int)t.TotalMinutes)
        : Loc.T("span.hoursMinutes", (int)t.TotalHours, t.Minutes);

    // ------------------------------------------------------------------ now playing
    private void OnActivity()
    {
        if (_library.Count == 0 && _scannedAt == default) ScanInBackground();
        else if (DateTime.UtcNow - _scannedAt > TimeSpan.FromMinutes(15)) ScanInBackground();
        var procs = _shell.Activity.Processes;
        var classifier = _shell.Detective.Classifier;
        ProcInfo? best = null; InstalledGame? match = null;
        foreach (var p in procs)
        {
            if (p.IsSystem || p.Path == null) continue;
            var g = _library.Where(x => x.InstallDir != null && p.Path.StartsWith(x.InstallDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(x => x.InstallDir!.Length).FirstOrDefault();
            var known = g != null || classifier.IsKnownGame(p.Name);
            // A game shows a window or draws on the graphics card; helper tools in a game folder (crash reporters) do neither.
            if (!known || !(p.HasWindow || p.GpuPercent > 5)) continue;
            if (best == null || p.GpuPercent + p.CpuPercent > best.GpuPercent + best.CpuPercent) { best = p; match = g; }
        }
        ShellViewModel.Ui(() => Update(best, match));
    }

    private void Update(ProcInfo? p, InstalledGame? g)
    {
        var now = Now;
        if (p == null)
        {
            if (now.IsPlaying) EndSession();
            return;
        }
        if (!now.IsPlaying || now.Pid != p.Pid)
        {
            if (now.IsPlaying) EndSession();
            now.Pid = p.Pid;
            now.StartedUtc = p.StartedLocal == DateTime.MinValue ? DateTime.UtcNow : p.StartedLocal.ToUniversalTime();
            now.Title = g?.Name ?? p.Title;
            now.Launcher = g?.Launcher ?? "";
            _currentLauncher = g?.Launcher;
            _cpuSum = _gpuSum = 0; _n = 0; _maxCpuT = _maxGpuT = null; _peakMb = 0;
            now.IsPlaying = true;
            Log.Info("GameCenter", $"Playing: {now.Title} (pid {p.Pid})");
        }
        now.Duration = Span(DateTime.UtcNow - now.StartedUtc);
        now.Cpu = p.CpuPercent;
        now.Gpu = p.GpuPercent;
        now.Memory = BytesConverter.Format(p.MemoryBytes);
        now.Vram = p.VramBytes > 0 ? BytesConverter.Format(p.VramBytes) : "—";
        _cpuSum += p.CpuPercent; _gpuSum += p.GpuPercent; _n++;
        _peakMb = Math.Max(_peakMb, p.MemoryBytes / 1048576.0);
        if (_shell.Monitoring.Last is { } s)
        {
            if (s.CpuTemp is { } ct) _maxCpuT = Math.Max(_maxCpuT ?? 0, ct);
            if (s.GpuTemp is { } gt) _maxGpuT = Math.Max(_maxGpuT ?? 0, gt);
        }
    }

    private void EndSession()
    {
        var now = Now;
        var session = new GameSession
        {
            Name = now.Title, Launcher = _currentLauncher, StartUtc = now.StartedUtc, EndUtc = DateTime.UtcNow,
            AvgCpu = _n > 0 ? _cpuSum / _n : 0, AvgGpu = _n > 0 ? _gpuSum / _n : 0, MaxCpuTemp = _maxCpuT, MaxGpuTemp = _maxGpuT, PeakMemoryMb = _peakMb,
        };
        now.IsPlaying = false;
        now.Pid = 0;
        if (session.Duration < TimeSpan.FromMinutes(1)) return;   // a launcher check, a crash at start: not a session
        _sessions.Add(session);
        if (_sessions.Count > 500) _sessions.RemoveRange(0, _sessions.Count - 500);
        try { Json.WriteAtomic(SessionsFile, _sessions); } catch (Exception ex) { Log.Warn("GameCenter", ex.Message); }
        Publish();
    }

    public void Launch(GameCard? card)
    {
        if (card?.Game.LaunchUri is { } uri) Dialogs.OpenUri(uri);
    }
}
