using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameCore.BenchmarkManager;
using FrameCore.BenchmarkManager.Cities2;
using FrameCore.BenchmarkManager.Detective;
using FrameCore.Core;
using FrameCore.Core.Elevation;
using FrameCore.Core.Localization;
using FrameCore.Core.Models;
using FrameCore.Core.Platform;
using FrameCore.GpuManager;
using FrameCore.UI.Infrastructure;
using FrameCore.UI.Services;

namespace FrameCore.UI.ViewModels;

public sealed partial class Cs2ActionRow : ObservableObject
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Icon { get; init; } = "Icon.Check";
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private bool _done;
    [ObservableProperty] private bool _isSelected = true;
}

public sealed partial class FreeRamRow : ObservableObject
{
    public string Name { get; init; } = "";
    public double MemoryMb { get; init; }
    public string Memory => MemoryMb >= 1024 ? (MemoryMb / 1024).ToString("0.0", CultureInfo.CurrentCulture) + " Go" : MemoryMb.ToString("0", CultureInfo.CurrentCulture) + " Mo";
    public string Reason { get; init; } = "";
    public List<int> Pids { get; init; } = new();
    public double Fraction { get; init; }
    [ObservableProperty] private bool _isSelected;
}

public sealed class Cs2ModRow
{
    public string Name { get; init; } = "";
    public string Size { get; init; } = "";
    public double Fraction { get; init; }
    public string Kind { get; init; } = "";
    public string? Url { get; init; }
    public string Extra { get; init; } = "";
}

public sealed class Cs2IssueRow
{
    public string Source { get; init; } = "";
    public int Count { get; init; }
    public string Sample { get; init; } = "";
    public string? Url { get; init; }
}

public sealed class BottleneckRow
{
    public string Title { get; init; } = "";
    public string Evidence { get; init; } = "";
    public string Advice { get; init; } = "";
    public double Fraction { get; init; }
    public string Score { get; init; } = "";
    public string Key { get; init; } = "Info";
}

public sealed class Cs2HealthRow
{
    public string Title { get; init; } = "";
    public string Value { get; init; } = "";
    public string Advice { get; init; } = "";
    public string? Action { get; init; }
    public string ActionLabel { get; init; } = "";
    /// <summary>Success | Warning | Danger (colour of the dot).</summary>
    public string Key { get; init; } = "Success";
    public bool Ok => Key == "Success";
    public bool HasAction => Action != null && !Ok;
}

public sealed class Cs2AdviceRow
{
    public string Area { get; init; } = "";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string ImpactText { get; init; } = "";
    public string ImpactKey { get; init; } = "Info";
}

/// <summary>Cities: Skylines II page: measure a real session, fix what can be fixed automatically, guide the rest.</summary>
public sealed partial class Cities2ViewModel : ObservableObject, IPageActivated
{
    private readonly ShellViewModel _shell;
    private CancellationTokenSource? _cts;
    private Cs2Inventory? _inv;
    private static string SessionsDir => Path.Combine(AppPaths.Root, "Cities2");

    public ObservableCollection<Cs2ActionRow> Actions { get; } = new();
    public ObservableCollection<FreeRamRow> FreeRam { get; } = new();
    public ObservableCollection<Cs2ModRow> Mods { get; } = new();
    public ObservableCollection<Cs2IssueRow> Issues { get; } = new();
    public ObservableCollection<BottleneckRow> Bottlenecks { get; } = new();
    public ObservableCollection<Cs2AdviceRow> Advice { get; } = new();
    public ObservableCollection<ChartBar> SessionBars { get; } = new();
    public ObservableCollection<BiosScreen> GameScreens { get; } = new();
    public ObservableCollection<Cs2HealthRow> Health { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HealthFraction))] private double _healthScore;
    public double HealthFraction => HealthScore / 100;
    [ObservableProperty] private string _healthTitle = "";
    [ObservableProperty] private string _healthSummary = "";
    [ObservableProperty] private string _healthKey = "Success";
    [ObservableProperty] private double[] _liveFps = Array.Empty<double>();
    [ObservableProperty] private double _fpsMax = 30;
    [ObservableProperty] private string _stutterText = "—";
    [ObservableProperty] private bool _preparing;

    [ObservableProperty] private bool _gameFound;
    /// <summary>The game or its data is on this PC (the home page then shows its card).</summary>
    [ObservableProperty] private bool _detected;
    [ObservableProperty] private string _installText = "";
    /// <summary>One short line under the title ("Game found: Steam, version 1.2.5"); the paths and counts fold under Details.</summary>
    [ObservableProperty] private string _installShort = "";
    [ObservableProperty] private string _modsText = "";
    [ObservableProperty] private string _machineText = "";
    [ObservableProperty] private string _verdictTitle = "";
    [ObservableProperty] private string _verdictText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLiveCharts))] private bool _analyzing;
    [ObservableProperty] private double _analyzeProgress;
    [ObservableProperty] private string _analyzeStatus = "";
    [ObservableProperty] private string _fpsText = "—";
    [ObservableProperty] private string _lowText = "—";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLiveCharts))] private bool _hasSession;
    /// <summary>The four small charts only once there is something to draw (during or after a measurement), never as empty grids.</summary>
    public bool ShowLiveCharts => Analyzing || HasSession;
    [ObservableProperty] private double[] _liveRam = Array.Empty<double>();
    [ObservableProperty] private double[] _livePaging = Array.Empty<double>();
    [ObservableProperty] private double[] _liveCpu = Array.Empty<double>();
    [ObservableProperty] private double[] _liveGpu = Array.Empty<double>();
    [ObservableProperty] private double _pagingMax = 500;
    [ObservableProperty] private string _ramNow = "";
    [ObservableProperty] private string _actionsResult = "";
    [ObservableProperty] private string _freeRamResult = "";
    [ObservableProperty] private string _presetStyle = "quality";
    [ObservableProperty] private string _settingsBackupText = "";

    public Cities2ViewModel(ShellViewModel shell) => _shell = shell;

    public void OnActivated() { if (_inv == null) _ = ScanAsync(); }

    /// <summary>UI tour only: shows the page as it looks on another PC (screenshots of the reference configuration).</summary>
    internal Cs2Machine? Simulated { get; set; }

    private Cs2Machine Machine()
    {
        if (Simulated != null) return Simulated;
        var p = _shell.Diagnostic?.Profile;
        var m = new Cs2Machine();
        if (p == null) return m;
        m.RamGb = p.Memory.TotalBytes / 1073741824.0;
        m.RamSpeedMts = p.Memory.ConfiguredSpeedMts;
        m.RamSticks = p.Memory.Modules.Count;
        m.RamSlots = p.Memory.SlotsTotal;
        m.DualChannel = p.Memory.Modules.Count >= 2 ? true : p.Memory.Modules.Count == 1 ? false : null;
        var gpu = p.PrimaryGpu;
        m.GpuName = gpu?.Name ?? ""; m.VramGb = (gpu?.DedicatedVramBytes ?? 0) / 1073741824.0; m.Nvidia = gpu?.Vendor == Core.Hardware.GpuVendor.Nvidia;
        m.CpuName = p.Cpu.Name;
        var d = p.Displays.FirstOrDefault(x => x.IsPrimary) ?? p.Displays.FirstOrDefault();
        if (d != null) { m.ScreenHeight = d.CurrentHeight; m.RefreshHz = d.CurrentRefreshHz; }
        m.BoardBrand = p.Board.Manufacturer;
        return m;
    }

    [RelayCommand]
    public async Task ScanAsync()
    {
        var folders = WindowsOptimization.Executors.GameLibraryFolders.Detect(_shell.Services.Registry).ToList();
        _inv = await Task.Run(() => Cs2Scanner.Scan(folders));
        ShowInventory(_inv);
    }

    /// <summary>Fills the page from an inventory (also used by the UI tour with a simulated one).</summary>
    public void ShowInventory(Cs2Inventory inv)
    {
        _inv = inv;
        var m = Machine();
        GameFound = inv.Install.Found;
        Detected = inv.Install.Found || inv.Install.UserDataExists;
        InstallText = inv.Install.Found
            ? Loc.T("cs2.install.found", inv.Install.Platform ?? "?", inv.Install.Version ?? "?", inv.Install.GameDir ?? "")
            : Loc.T(inv.Install.UserDataExists ? "cs2.install.dataOnly" : "cs2.install.none");
        InstallShort = inv.Install.Found
            ? Loc.T("cs2.install.short", inv.Install.Platform ?? "?", inv.Install.Version ?? "?", inv.Mods.Count)
            : InstallText;
        ModsText = Loc.T("cs2.mods.summary", inv.Mods.Count, (inv.ModsBytes / 1073741824.0).ToString("0.0"), inv.CodeMods, inv.Mods.Count - inv.CodeMods,
            inv.Saves, (inv.SavesBytes / 1073741824.0).ToString("0.0"));
        MachineText = Loc.T("cs2.machine", m.CpuName, m.RamGb.ToString("0"), m.RamSpeedMts?.ToString() ?? "?", m.RamSticks, m.GpuName, m.VramGb.ToString("0"));
        Mods.Clear();
        var max = Math.Max(1, inv.Mods.Select(x => x.SizeBytes).DefaultIfEmpty().Max());
        foreach (var mod in inv.Mods.Take(15))
            Mods.Add(new Cs2ModRow
            {
                Name = mod.Name, Size = (mod.SizeBytes / 1048576.0).ToString("N0", CultureInfo.CurrentCulture) + " Mo", Fraction = (double)mod.SizeBytes / max,
                Kind = Loc.T(mod.HasCode ? (mod.HasAssets ? "cs2.mod.both" : "cs2.mod.code") : "cs2.mod.assets"),
                Url = mod.Local || !mod.Id.All(char.IsDigit) ? null : $"https://mods.paradoxplaza.com/mods/{mod.Id}/Windows",
                Extra = mod.DuplicateVersions > 0 ? Loc.T("cs2.mod.duplicates", mod.DuplicateVersions) : "",
            });
        Issues.Clear();
        foreach (var i in inv.LogIssues)
            Issues.Add(new Cs2IssueRow { Source = i.Source, Count = i.Count, Sample = i.Sample, Url = i.ModId is { } id && id.All(char.IsDigit) ? $"https://mods.paradoxplaza.com/mods/{id}/Windows" : null });
        BuildActions();
        BuildAdvice(LoadSessions().LastOrDefault()?.Bottlenecks);
        BuildPreset();
        LoadSessionBars();
        SettingsBackupText = inv.SettingsModified is { } t ? Loc.T("cs2.settingsFile", t.ToString("g")) : Loc.T("cs2.settingsMissing");
        RunHealth();
    }

    private void BuildAdvice(IReadOnlyList<Cs2Bottleneck>? last)
    {
        Advice.Clear();
        if (_inv == null) return;
        foreach (var a in Cs2Advisor.Advise(Machine(), _inv, last))
            Advice.Add(new Cs2AdviceRow
            {
                Area = Loc.T("cs2.area." + a.Area), Title = a.Title, Detail = a.Detail,
                ImpactText = Loc.T("cs2.impact." + a.Impact), ImpactKey = a.Impact == 3 ? "Accent" : a.Impact == 2 ? "Info" : "Neutral",
            });
    }

    partial void OnPresetStyleChanged(string value) => BuildPreset();

    private static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    /// <summary>The game's Options screens drawn by FrameCore with the values advised for this PC.</summary>
    private void BuildPreset()
    {
        GameScreens.Clear();
        var preset = Cs2Advisor.Preset(Machine(), PresetStyle);
        foreach (var section in new[] { "display", "quality", "advanced" })
        {
            var rows = preset.Where(p => p.Section == section).Select(p => new BiosScreenRow { Label = p.Name, Value = p.Value, Highlight = p.Highlight }).ToList();
            if (rows.Count == 0) continue;
            GameScreens.Add(new BiosScreen
            {
                Title = Loc.T("cs2.screen.title"), Accent = B("#3FA9F5"), Bar = B("#0C1A2B"),
                Tabs = new[] { "general", "graphics", "gameplay", "interface", "audio", "input" }.Select(t => new BiosTab { Name = Loc.T("cs2.tab." + t), Active = t == "graphics" }).ToList(),
                Breadcrumb = Loc.T("cs2.screen.section." + section), Rows = rows, Footer = Loc.T("cs2.screen.footer"),
            });
        }
        PresetRows.Clear();
        foreach (var p in preset) PresetRows.Add(p);
    }

    public ObservableCollection<Cs2Setting> PresetRows { get; } = new();

    // ------------------------------------------------------------------ automatic actions
    private static readonly string[] WindowsTweaks = { "gaming.gamemode", "gaming.dvr.background", "gaming.dvr.capture", "graphics.hags", "graphics.windowed", "power.boost.aggressive", "privacy.backgroundapps", "widgets.disable", "content.silentapps" };

    private void BuildActions()
    {
        Actions.Clear();
        void Add(string key, string icon) => Actions.Add(new Cs2ActionRow { Key = key, Icon = icon, Title = Loc.T("cs2.act." + key + ".title"), Detail = Loc.T("cs2.act." + key + ".detail") });
        Add("gpu", "Icon.Gpu"); Add("profile", "Icon.Games"); Add("windows", "Icon.Optimize"); Add("pagefile", "Icon.Disk"); Add("defender", "Icon.Shield"); Add("backup", "Icon.Save");
        RefreshActionStates();
    }

    private void RefreshActionStates()
    {
        foreach (var a in Actions)
        {
            a.State = a.Key switch
            {
                "gpu" => _inv?.Install.ExePath is { } exe && GpuPreferences.Read(_shell.Services.Registry).Any(p => string.Equals(p.ExePath, exe, StringComparison.OrdinalIgnoreCase) && p.Preference == GpuPreference.HighPerformance)
                    ? Loc.T("cs2.state.done") : _inv?.Install.Found == true ? Loc.T("cs2.state.todo") : Loc.T("cs2.state.needGame"),
                "profile" => _shell.GameProfile.Enabled ? Loc.T("cs2.state.done") : Loc.T("cs2.state.todo"),
                "windows" or "pagefile" or "defender" => TweakState(a.Key),
                "backup" => _inv?.SettingsModified != null ? Loc.T("cs2.state.available") : Loc.T("cs2.state.needGame"),
                _ => "",
            };
            a.Done = a.State == Loc.T("cs2.state.done") || a.State == Loc.T("cs2.state.na");
            // The Defender exclusion is a security trade-off: never ticked for the user.
            a.IsSelected = !a.Done && a.State != Loc.T("cs2.state.needGame") && a.Key != "defender";
        }
    }

    // ------------------------------------------------------------------ express check
    /// <summary>Facts read in a second (no measurement) → score and checklist with a fix button where FrameCore can act.</summary>
    public void RunHealth()
    {
        var p = _shell.Diagnostic?.Profile;
        var m = Machine();
        var f = new Cs2Facts
        {
            RamGb = m.RamGb, RamSpeedMts = m.RamSpeedMts, DualChannel = m.DualChannel, Nvidia = m.Nvidia,
            RamRatedMts = p?.Memory.Modules.Select(x => x.RatedSpeedMts ?? x.PartNumberSpeedMts).Where(x => x is > 0).Max(),
            AvailableRamGb = _shell.Monitoring.Last?.Memory.AvailableBytes / 1073741824.0,
            GameFound = _inv?.Install.Found == true, Mods = _inv?.Mods.Count ?? 0, Exceptions = _inv?.Exceptions ?? 0,
            PagefileSized = Actions.FirstOrDefault(a => a.Key == "pagefile")?.Done == true && TweakState("pagefile") == Loc.T("cs2.state.done"),
            GpuPreferenceSet = Actions.FirstOrDefault(a => a.Key == "gpu")?.Done == true,
            GameProfileOn = _shell.GameProfile.Enabled,
        };
        if (Simulated != null) { f.RamRatedMts = 3200; f.AvailableRamGb ??= 4.1; }
        var evals = _shell.Diagnostic?.Evaluations?.Where(x => WindowsTweaks.Contains(x.Tweak.Id) && x.Compatible).ToList();
        if (evals != null) { f.WindowsTweaksTotal = evals.Count; f.WindowsTweaksApplied = evals.Count(x => x.Status == TweakStatus.Applied); }
        if (p?.PrimaryGpu?.DriverDate is { } dd) f.DriverAgeDays = (int)(DateTime.Now - dd).TotalDays;
        if (_inv?.Install.GameDir is { } dir && Path.GetPathRoot(dir) is { Length: >= 2 } root)
        {
            var letter = root[..1].ToUpperInvariant();
            var disk = p?.Storage.FirstOrDefault(d => d.Volumes.Any(v => v.Letter.StartsWith(letter, StringComparison.OrdinalIgnoreCase)));
            if (disk != null && disk.Media != Core.Hardware.MediaKind.Unknown) f.GameOnSsd = disk.Media != Core.Hardware.MediaKind.Hdd;
            try { f.GameDriveFreeGb = new DriveInfo(root).AvailableFreeSpace / 1073741824.0; } catch { }
        }
        var checks = Cs2Health.Run(f);
        Health.Clear();
        foreach (var c in checks)
            Health.Add(new Cs2HealthRow
            {
                Title = c.Title, Value = c.Value, Advice = c.Advice, Action = c.Action,
                ActionLabel = c.Action is { } a && a.StartsWith("nav:") ? Loc.T("cs2.hc.open") : Loc.T("cs2.hc.fix"),
                Key = c.Status == "ok" ? "Success" : c.Status == "warn" ? "Warning" : "Danger",
            });
        HealthScore = Cs2Health.Score(checks);
        var bad = checks.Count(c => c.Status == "bad"); var warn = checks.Count(c => c.Status == "warn");
        HealthKey = HealthScore >= 80 ? "Success" : HealthScore >= 55 ? "Warning" : "Danger";
        HealthTitle = Loc.T(HealthScore >= 80 ? "cs2.hc.good" : HealthScore >= 55 ? "cs2.hc.fair" : "cs2.hc.poor");
        HealthSummary = Loc.T("cs2.hc.summary", checks.Count(c => c.Status == "ok"), warn, bad);
    }

    [RelayCommand]
    private async Task HealthAction(string? action)
    {
        switch (action)
        {
            case null: return;
            case "ram": await PrepareGame(); return;
            case { } a when a.StartsWith("nav:"): _shell.Navigate(a[4..]); return;
            case { } a when a.StartsWith("act:"):
                foreach (var r in Actions) r.IsSelected = r.Key == a[4..] && !r.Done;
                await ApplyActions();
                return;
        }
    }

    /// <summary>One click before playing: list what can be closed, close the dispensable ones (after confirmation), re-check.</summary>
    [RelayCommand]
    private async Task PrepareGame()
    {
        if (Preparing) return;
        Preparing = true;
        try
        {
            await PrepareFreeRam();
            if (FreeRam.Any(r => r.IsSelected)) await CloseSelected();
            RunHealth();
        }
        finally { Preparing = false; }
    }

    private IEnumerable<string> TweakIds(string key) => key switch
    {
        "windows" => WindowsTweaks, "pagefile" => new[] { "cities2.pagefile" }, "defender" => new[] { "cities2.defender.exclude" }, _ => Array.Empty<string>(),
    };

    private string TweakState(string key)
    {
        var evals = _shell.Diagnostic?.Evaluations;
        var ids = TweakIds(key).ToList();
        var e = evals?.Where(x => ids.Contains(x.Tweak.Id)).ToList() ?? new();
        if (e.Count == 0) return Loc.T("cs2.state.todo");
        if (e.All(x => !x.Compatible)) return Loc.T("cs2.state.na");
        if (e.All(x => x.Status == TweakStatus.Applied || !x.Compatible)) return Loc.T("cs2.state.done");
        return Loc.T("cs2.state.partial", e.Count(x => x.Status == TweakStatus.Applied), e.Count(x => x.Compatible));
    }

    [RelayCommand]
    private async Task ApplyActions()
    {
        var rows = Actions.Where(a => a.IsSelected && !a.Done).ToList();
        if (rows.Count == 0) { Dialogs.Info(Loc.T("cs2.title"), Loc.T("cs2.act.nothing")); return; }
        if (!Dialogs.Confirm(Loc.T("cs2.act.confirm.title"), Loc.T("cs2.act.confirm"), Loc.T("common.apply"), false, rows.Select(r => $"{r.Title} — {r.Detail}"))) return;
        _shell.IsBusy = true;
        var lines = new List<string>();
        try
        {
            foreach (var r in rows)
            {
                _shell.BusyText = r.Title;
                switch (r.Key)
                {
                    case "gpu" when _inv?.Install.ExePath is { } exe:
                        var g = await Task.Run(() => GpuPreferences.Set(_shell.Services.Engine, exe, GpuPreference.HighPerformance));
                        lines.Add((g.Success ? "✓ " : "✗ ") + r.Title + (g.Success ? "" : " — " + g.Error));
                        break;
                    case "profile":
                        _shell.Services.Settings.Cs2PriorityBoost = true;
                        if (_shell.Services.Settings.GameProfileLevel < ProfileLevel.Maximum) _shell.Services.Settings.GameProfileLevel = ProfileLevel.Maximum;
                        _shell.GameProfile.Enabled = true;
                        lines.Add("✓ " + r.Title);
                        break;
                    case "windows" or "pagefile" or "defender":
                    {
                        var tweaks = TweakIds(r.Key).Select(id => _shell.Services.Catalog.Find(id)).Where(t => t != null).Cast<TweakDefinition>().ToList();
                        var res = await _shell.TweakService.ApplyAsync(tweaks, new LocalizedText("Cities: Skylines II — " + r.Title, "Cities: Skylines II — " + r.Title),
                            null, false, new Progress<string>(s => _shell.BusyText = s));
                        lines.Add($"{(res.Failed == 0 ? "✓" : "✗")} {r.Title} — {TweakService.Summary(res)}");
                        break;
                    }
                    case "backup":
                        lines.Add((BackupSettings() ? "✓ " : "✗ ") + r.Title);
                        break;
                }
            }
            await _shell.RefreshEvaluationsAsync();
        }
        catch (ElevationDeclinedException) { lines.Add(Loc.T("elevation.declined")); }
        catch (Exception ex) { Log.Error("Cities2", "Actions failed", ex); lines.Add(ex.Message); }
        finally { _shell.IsBusy = false; _shell.BusyText = ""; }
        ActionsResult = string.Join("\n", lines);
        RefreshActionStates();
        RunHealth();
    }

    private static string BackupDir => Path.Combine(AppPaths.Backups, "Cities2");

    /// <summary>Copy of the game's settings file (graphics, gameplay) before changing anything in the game.</summary>
    public bool BackupSettings()
    {
        try
        {
            var src = Path.Combine(_inv?.Install.UserDataDir ?? Cs2Scanner.DefaultUserDataDir, "Settings.coc");
            if (!File.Exists(src)) return false;
            Directory.CreateDirectory(BackupDir);
            File.Copy(src, Path.Combine(BackupDir, $"Settings-{DateTime.Now:yyyyMMdd-HHmmss}.coc"), true);
            SettingsBackupText = Loc.T("cs2.backup.done", Directory.GetFiles(BackupDir, "Settings-*.coc").Length);
            return true;
        }
        catch (Exception ex) { Log.Warn("Cities2", "Backup: " + ex.Message); return false; }
    }

    [RelayCommand]
    private void RestoreSettings()
    {
        var latest = Directory.Exists(BackupDir) ? Directory.GetFiles(BackupDir, "Settings-*.coc").OrderByDescending(x => x).FirstOrDefault() : null;
        if (latest == null) { Dialogs.Info(Loc.T("cs2.title"), Loc.T("cs2.backup.none")); return; }
        if (Process.GetProcessesByName(Cs2Scanner.ExeName).Length > 0) { Dialogs.Info(Loc.T("cs2.title"), Loc.T("cs2.backup.closeGame")); return; }
        if (!Dialogs.Confirm(Loc.T("cs2.backup.restoreTitle"), Loc.T("cs2.backup.restoreDetail", Path.GetFileName(latest)), Loc.T("common.restore"))) return;
        try
        {
            BackupSettings(); // the current file is kept too: restoring again undoes this
            File.Copy(latest, Path.Combine(_inv?.Install.UserDataDir ?? Cs2Scanner.DefaultUserDataDir, "Settings.coc"), true);
            SettingsBackupText = Loc.T("cs2.backup.restored", Path.GetFileName(latest));
        }
        catch (Exception ex) { Log.Warn("Cities2", "Restore settings: " + ex.Message); Dialogs.Info(Loc.T("cs2.title"), ex.Message); }
    }

    // ------------------------------------------------------------------ free RAM before playing
    private static readonly HashSet<string> KeepRunning = new(StringComparer.OrdinalIgnoreCase) { "steam", "steamwebhelper", "steamservice", "cities2", "framecore", "discord" };

    [RelayCommand]
    private async Task PrepareFreeRam()
    {
        var verdicts = await Task.Run(() => _shell.Detective.InspectProcesses(TimeSpan.FromSeconds(2), CancellationToken.None));
        FreeRam.Clear();
        var candidates = verdicts.Where(v => !v.Protected && !v.IsGame && v.Tier <= ProcessTier.Useful && !KeepRunning.Contains(v.Name) && v.MemoryMb >= 80
                                             && v.Category is not ("system" or "security" or "audio" or "peripheral" or "anticheat" or "driver"))
            .OrderByDescending(v => v.MemoryMb).Take(20).ToList();
        var max = Math.Max(1, candidates.Select(c => c.MemoryMb).DefaultIfEmpty().Max());
        foreach (var v in candidates)
            FreeRam.Add(new FreeRamRow
            {
                Name = v.Instances > 1 ? $"{v.Name} ×{v.Instances}" : v.Name, MemoryMb = v.MemoryMb, Pids = v.Pids, Fraction = v.MemoryMb / max,
                Reason = Loc.T("tier." + v.Tier) + " · " + v.Reason,
                // Pre-ticked: dispensable programs, and browsers (often several GB) — open apps are ticked only if dispensable.
                IsSelected = v.Tier <= ProcessTier.LowValue || v.Category == "browser",
            });
        var mem = _shell.Monitoring.Last?.Memory;
        RamNow = mem == null ? "" : Loc.T("cs2.ram.now", (mem.AvailableBytes / 1073741824.0).ToString("0.0"), (mem.TotalBytes / 1073741824.0).ToString("0"));
        FreeRamResult = FreeRam.Count == 0 ? Loc.T("cs2.ram.nothing") : "";
    }

    [RelayCommand]
    private async Task CloseSelected()
    {
        var rows = FreeRam.Where(r => r.IsSelected).ToList();
        if (rows.Count == 0) return;
        if (!Dialogs.Confirm(Loc.T("cs2.ram.confirmTitle"), Loc.T("cs2.ram.confirm"), Loc.T("cs2.ram.close"), false, rows.Select(r => $"{r.Name} — {r.Memory}"))) return;
        var before = _shell.Monitoring.Last?.Memory.AvailableBytes ?? 0;
        var closed = 0;
        await Task.Run(() => { foreach (var pid in rows.SelectMany(r => r.Pids)) if (ProcessControl.Close(pid)) closed++; });
        await Task.Delay(2500);
        var after = _shell.Monitoring.Last?.Memory.AvailableBytes ?? before;
        FreeRamResult = Loc.T("cs2.ram.freed", closed, Math.Max(0, (after - before) / 1073741824.0).ToString("0.0"));
        foreach (var r in rows) FreeRam.Remove(r);
    }

    // ------------------------------------------------------------------ session analysis
    [RelayCommand]
    private async Task Analyze()
    {
        if (Analyzing) return;
        var game = Process.GetProcessesByName(Cs2Scanner.ExeName).FirstOrDefault();
        if (game == null) { Dialogs.Info(Loc.T("cs2.analyze.title"), Loc.T("cs2.analyze.noGame")); return; }
        var pid = game.Id;
        game.Dispose();
        try { await Task.Run(() => _shell.Privileged.Ensure()); } catch { }
        Analyzing = true; AnalyzeProgress = 0; HasSession = false;
        _cts = new CancellationTokenSource();
        const int seconds = 60;
        var session = new Cs2Session
        {
            RamTotalGb = (_shell.Monitoring.Last?.Memory.TotalBytes ?? 0) / 1073741824.0,
            VramTotalGb = _shell.Monitoring.Last?.PrimaryGpu?.DedicatedTotalBytes / 1073741824.0,
            Label = DateTime.Now.ToString("g"),
        };
        var folders = WindowsOptimization.Executors.GameLibraryFolders.Detect(_shell.Services.Registry).ToList();
        // Errors already in the logs when the measurement starts (the game rewrites Player.log at each launch).
        var exceptionsBefore = (await Task.Run(() => Cs2Scanner.Scan(folders))).Exceptions;
        var ram = new List<double>(); var paging = new List<double>(); var cpu = new List<double>(); var gpu = new List<double>();
        try
        {
            var capture = Task.Run(() =>
            {
                try { return _shell.Privileged.CaptureEtw(new CaptureRequest { ProcessId = pid, ProcessName = Cs2Scanner.ExeName, DurationSeconds = seconds }); }
                catch (Exception ex) { return new CaptureResult { Error = ex.Message }; }
            });
            using var pdh = new PdhQuery();
            pdh.Add("paging", @"\Memory\Pages Input/sec");
            pdh.Collect();
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < seconds && !_cts.IsCancellationRequested)
            {
                await Task.Delay(1000);
                pdh.Collect();
                var s = _shell.Monitoring.Last;
                double ws = 0;
                try { using var p = Process.GetProcessById(pid); ws = p.WorkingSet64 / 1073741824.0; } catch { break; }
                var sample = new Cs2Sample
                {
                    CpuTotal = s?.Cpu.TotalPercent ?? 0, CpuMaxCore = s?.Cpu.MaxCorePercent ?? 0, GpuUtil = s?.PrimaryGpu?.UtilizationPercent,
                    VramUsedGb = s?.PrimaryGpu?.DedicatedUsedBytes / 1073741824.0, RamUsedPercent = s?.Memory.UsedPercent ?? 0,
                    CommitGb = (s?.Memory.CommitBytes ?? 0) / 1073741824.0, PageReadsPerSec = pdh.Get("paging"), GameWorkingSetGb = ws,
                };
                session.Samples.Add(sample);
                ram.Add(sample.RamUsedPercent); paging.Add(sample.PageReadsPerSec ?? 0); cpu.Add(sample.CpuMaxCore); gpu.Add(sample.GpuUtil ?? 0);
                LiveRam = ram.ToArray(); LivePaging = paging.ToArray(); LiveCpu = cpu.ToArray(); LiveGpu = gpu.ToArray();
                PagingMax = Math.Max(200, paging.DefaultIfEmpty().Max() * 1.2);
                AnalyzeProgress = sw.Elapsed.TotalSeconds / seconds;
                AnalyzeStatus = Loc.T("cs2.analyze.status", (int)sw.Elapsed.TotalSeconds, seconds, sample.RamUsedPercent.ToString("0"), (sample.PageReadsPerSec ?? 0).ToString("0"),
                    sample.CpuMaxCore.ToString("0"), sample.GpuUtil?.ToString("0") ?? "–");
            }
            session.Seconds = sw.Elapsed.TotalSeconds;
            var cap = await capture;
            if (cap.Error == null && cap.FrameTimesMs.Count > 10)
            {
                var stats = FrameStatistics.Compute(cap.FrameTimesMs);
                session.AverageFps = stats.AverageFps; session.Low1Fps = stats.Low1PercentFps;
                var (fps, stutterSeconds, stutters) = Cs2SessionAnalyzer.Timeline(cap.FrameTimesMs);
                session.FpsPerSecond = fps; session.Stutters = stutters;
                session.StuttersDuringPaging = Cs2SessionAnalyzer.StutterPagingOverlap(stutterSeconds, session.Samples);
            }
            else session.FrameError = cap.Error;
            var inv = await Task.Run(() => Cs2Scanner.Scan(folders));
            session.NewExceptions = Math.Max(0, inv.Exceptions - exceptionsBefore);
            session.Bottlenecks = Cs2SessionAnalyzer.Analyze(session);
            if (session.Samples.Count >= 5) SaveSession(session); // a cancelled measurement of a few seconds proves nothing
            ShowSession(session);
            ShowInventory(inv);
        }
        catch (Exception ex) { Log.Error("Cities2", "Session analysis failed", ex); Dialogs.Error(ex.Message); }
        finally { Analyzing = false; AnalyzeStatus = ""; }
    }

    [RelayCommand] private void CancelAnalyze() => _cts?.Cancel();

    /// <summary>Shows a measured session (also used by the UI tour with a simulated one).</summary>
    public void ShowSession(Cs2Session s)
    {
        FpsText = s.AverageFps?.ToString("0.0", CultureInfo.CurrentCulture) ?? "—";
        LowText = s.Low1Fps?.ToString("0.0", CultureInfo.CurrentCulture) ?? "—";
        LiveRam = s.Samples.Select(x => x.RamUsedPercent).ToArray();
        LivePaging = s.Samples.Select(x => x.PageReadsPerSec ?? 0).ToArray();
        LiveCpu = s.Samples.Select(x => x.CpuMaxCore).ToArray();
        LiveGpu = s.Samples.Select(x => x.GpuUtil ?? 0).ToArray();
        PagingMax = Math.Max(200, LivePaging.DefaultIfEmpty().Max() * 1.2);
        LiveFps = s.FpsPerSecond.ToArray();
        FpsMax = Math.Max(30, LiveFps.DefaultIfEmpty().Max() * 1.15);
        StutterText = s.FpsPerSecond.Count == 0 ? "—" : s.Stutters.ToString(CultureInfo.CurrentCulture)
            + (s.StuttersDuringPaging is { } o ? "  ·  " + Loc.T("cs2.stutter.paging", o.ToString("0")) : "");
        Bottlenecks.Clear();
        foreach (var b in s.Bottlenecks)
            Bottlenecks.Add(new BottleneckRow
            {
                // A component that barely limits the game gets the "you have headroom" text, never the "it limits you" advice.
                Title = Loc.T("cs2.bn.title." + b.Kind), Evidence = b.Evidence,
                Advice = Loc.T(b.Score < 15 ? "cs2.bn.ok." + b.Kind : "cs2.bn.advice." + b.Kind),
                Fraction = b.Score / 100, Score = b.Score.ToString("0"), Key = b.Score >= 60 ? "Danger" : b.Score >= 35 ? "Warning" : b.Score >= 15 ? "Accent" : "Success",
            });
        var top = s.Bottlenecks.FirstOrDefault();
        VerdictTitle = top == null || top.Score < 15 ? Loc.T("cs2.verdict.none") : Loc.T("cs2.verdict.title", Loc.T("cs2.bn.title." + top.Kind));
        VerdictText = top == null ? "" : Loc.T("cs2.bn.advice." + top.Kind);
        HasSession = true;
        BuildAdvice(s.Bottlenecks);
    }

    private static void SaveSession(Cs2Session s)
    {
        try { Directory.CreateDirectory(SessionsDir); Json.WriteAtomic(Path.Combine(SessionsDir, $"session-{s.StartedUtc:yyyyMMddHHmmss}.json"), s); }
        catch (Exception ex) { Log.Warn("Cities2", ex.Message); }
    }

    private static List<Cs2Session> LoadSessions()
    {
        try
        {
            return Directory.Exists(SessionsDir)
                ? Directory.GetFiles(SessionsDir, "session-*.json").OrderBy(x => x).Select(f => Json.Read<Cs2Session>(f)).Where(x => x != null).Cast<Cs2Session>().ToList()
                : new();
        }
        catch { return new(); }
    }

    private void LoadSessionBars()
    {
        SessionBars.Clear();
        var list = LoadSessions().Where(s => s.AverageFps != null).TakeLast(12).ToList();
        if (list.Count == 0) return;
        var max = list.Max(s => s.AverageFps!.Value);
        foreach (var s in list)
            SessionBars.Add(new ChartBar
            {
                Label = s.StartedUtc.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture), Value = s.AverageFps!.Value.ToString("0"),
                Fraction = s.AverageFps.Value / Math.Max(1, max), IsCurrent = s == list[^1],
                Fill = s == list[^1] ? FrameCore.UI.Infrastructure.Palette.Cpu : FrameCore.UI.Infrastructure.Palette.CpuSoft,
                Tip = $"{s.StartedUtc.ToLocalTime():g}\n{s.AverageFps:0.0} FPS · 1 % low {s.Low1Fps:0.0}",
            });
        if (!HasSession) ShowSession(list[^1]);
    }

    /// <summary>Only the official Paradox Mods pages built by FrameCore itself are opened.</summary>
    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (url != null && url.StartsWith("https://mods.paradoxplaza.com/mods/", StringComparison.Ordinal)) Dialogs.OpenUri(url);
    }
    [RelayCommand] private void OpenCpuGuide() => _shell.Navigate("overclock");
}
