using System.Globalization;
using FrameCore.BenchmarkManager.Detective;
using FrameCore.BenchmarkManager.Games;
using FrameCore.BenchmarkManager.QuickBench;
using FrameCore.Core;
using FrameCore.Core.Hardware;
using FrameCore.Core.Localization;
using FrameCore.StorageManager;

namespace FrameCore.UI.Services;

/// <summary>One verifiable check behind a health score (shown as ✓ or ✗ with its explanation).</summary>
public sealed class ScoreCheck
{
    public bool Ok { get; set; }
    public string Text { get; set; } = "";
    public int Penalty { get; set; }
}

/// <summary>
/// Score of one component. Two different questions, never mixed:
/// Rank = where this model stands among the models FrameCore knows (its "class"); Health = whether this PC gets what this
/// model should give (cooling, link, memory profile, errors) — 100 when nothing wrong was found.
/// </summary>
public sealed class ComponentScore
{
    public string Key { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>0–100: share of the known models that are slower (null = model not in the table).</summary>
    public int? Rank { get; set; }
    public int RankOf { get; set; }
    /// <summary>entry | mid | high | top | unknown (+ capacity classes for memory and storage).</summary>
    public string Tier { get; set; } = "unknown";
    public int Health { get; set; } = 100;
    public List<ScoreCheck> Checks { get; set; } = new();
}

public sealed class HealthSummary
{
    public int? Power { get; set; }
    public int Health { get; set; }
    public List<ComponentScore> Components { get; set; } = new();
}

/// <summary>A problem found in Windows' logs or seen by FrameCore, with its probable cause and what to do.</summary>
public sealed class ProblemItem
{
    public DateTime Time { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Cause { get; set; } = "";
    public string Fix { get; set; } = "";
    /// <summary>"Danger" | "Warning" | "Info".</summary>
    public string Level { get; set; } = "Warning";
    public int Count { get; set; } = 1;
    /// <summary>nav:… (FrameCore can help) or null (manual steps only).</summary>
    public string? ActionId { get; set; }
    public string? ActionLabel { get; set; }
    public bool CanFix => ActionId != null;
    public string Icon { get; set; } = "Icon.Warning";
}

public sealed class DiskHealth
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Size { get; set; } = "";
    public double FreePercent { get; set; } = double.NaN;
    public double UsedFraction => double.IsNaN(FreePercent) ? 0 : (100 - FreePercent) / 100;
    public string FreeText { get; set; } = "";
    public string HealthText { get; set; } = "";
    public string HealthKey { get; set; } = "Neutral";
    /// <summary>Share of the rated life used (NVMe "Percentage Used" or Windows wear counter), null when unknown.</summary>
    public double? Wear { get; set; }
    public string WearText { get; set; } = "";
    public string WrittenText { get; set; } = "";
    public string LifeText { get; set; } = "";
    public string TempText { get; set; } = "";
    public string ErrorsText { get; set; } = "";
    public string LinkText { get; set; } = "";
    public string LinkKey { get; set; } = "Neutral";
    public string SpeedText { get; set; } = "";
    public List<string> Alerts { get; set; } = new();
    public bool HasAlerts => Alerts.Count > 0;
}

/// <summary>A product that answers an upgrade, with the price range seen recently (catalog/knowledge/upgrade-prices.json).</summary>
public sealed class PriceRef
{
    public string Name { get; set; } = "";
    public string Price { get; set; } = "";
    public string? Note { get; set; }
    /// <summary>Today's prices for this exact product (a shopping search: FrameCore sells nothing and earns nothing).</summary>
    public string SearchUrl => "https://www.google.com/search?tbm=shop&q=" + Uri.EscapeDataString(Name.Split(',')[0] + " " + (Name.Contains(',') ? Name.Split(',')[1] : ""));
}

/// <summary>Reference prices, dated, shipped with the release and checked when it was built.</summary>
public static class UpgradePrices
{
    private static (DateTime CheckedOn, string Note, Dictionary<string, List<PriceRef>> Groups)? _cache;

    public static (DateTime CheckedOn, string Note, Dictionary<string, List<PriceRef>> Groups) Load()
    {
        if (_cache is { } c) return c;
        var groups = new Dictionary<string, List<PriceRef>>();
        var note = ""; var checkedOn = DateTime.MinValue;
        try
        {
            var path = Path.Combine(AppPaths.CatalogDir, "knowledge", "upgrade-prices.json");
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var lang = Loc.Language == "en" ? "en" : "fr";
            checkedOn = DateTime.Parse(root.GetProperty("checkedOn").GetString()!, CultureInfo.InvariantCulture);
            note = root.GetProperty("note").GetProperty(lang).GetString() ?? "";
            foreach (var g in root.GetProperty("groups").EnumerateObject())
                groups[g.Name] = g.Value.EnumerateArray().Select(x => new PriceRef
                {
                    Name = x.GetProperty("name").GetString() ?? "", Price = x.GetProperty("price").GetString() ?? "",
                    Note = x.TryGetProperty("note", out var n) ? n.GetProperty(lang).GetString() : null,
                }).ToList();
        }
        catch (Exception ex) { Log.Warn("Upgrade", "prices: " + ex.Message); }
        _cache = (checkedOn, note, groups);
        return _cache.Value;
    }

    public static void Reset() => _cache = null;
}

public sealed class UpgradeAdvice : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private bool _isSelected;
    /// <summary>Opened in the "Potential gain" panel.</summary>
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public string Title { get; set; } = "";
    /// <summary>Which advice it is ("xmp", "ram32", "gpu"…).</summary>
    public string Key { get; set; } = "";
    /// <summary>Price group of the products that answer it ("ram32-ddr5", "gpu", "ssd"…), null when nothing is to be bought.</summary>
    public string? Kind { get; set; }
    /// <summary>This is what holds the PC back the most in games (the limit, not a comfort).</summary>
    public bool Bottleneck { get; set; }
    /// <summary>What doing it involves (time, difficulty, compatibility).</summary>
    public string How { get; set; } = "";
    public List<PriceRef> Products { get; set; } = new();
    public bool HasProducts => Products.Count > 0;
    /// <summary>"free", "big", "medium", "small": the colour code of the list.</summary>
    public string ImpactKey => Budget == "free" ? "free" : Impact >= 75 ? "big" : Impact >= 50 ? "medium" : "small";
    public string ImpactText => Loc.T("upgrade.impact." + ImpactKey);
    public string ImpactColor => ImpactKey switch { "free" => "#16A34A", "big" => "#E8541C", "medium" => "#D98A00", _ => "#2F7BF6" };
    public string Why { get; set; } = "";
    public string Gain { get; set; } = "";
    /// <summary>free | small | medium | large</summary>
    public string Budget { get; set; } = "small";
    public string BudgetText => Loc.T("upgrade.budget." + Budget);
    /// <summary>"Free" is already said by the impact label: the budget is not repeated next to it.</summary>
    public bool ShowBudget => Budget != "free";
    public bool MainBottleneck { get; set; }
    public string BottleneckText => Loc.T(MainBottleneck ? "upgrade.bottleneck" : "upgrade.bottleneck.also");
    public int Impact { get; set; }
    public string Component { get; set; } = "System";
    public int Rank { get; set; }
}

/// <summary>Builds the "PC health" page from what FrameCore already measured: profile, benchmarks, logs, incidents.</summary>
public static class PcHealthService
{
    private static string F(double v, string f = "0") => v.ToString(f, CultureInfo.CurrentCulture);

    // ================================================================== scores
    public static HealthSummary Score(MachineProfile p, GameLibrary lib, QuickBenchResult? bench, IReadOnlyList<StabilityEvent> events,
                                      IReadOnlyList<Incident> incidents, IReadOnlyList<NvmeLink> links)
    {
        var s = new HealthSummary();
        var recent = DateTime.Now.AddDays(-30);
        var ev = events.Where(e => e.Time >= recent).ToList();
        var inc = incidents.Where(i => i.Time >= recent).ToList();

        // ---- processor
        var cpu = new ComponentScore { Key = "Cpu", Model = p.Cpu.Name };
        var (cpuPerf, _) = lib.MatchCpu(p.Cpu.Name);
        if (cpuPerf != null)
        {
            cpu.Rank = RankAmong(cpuPerf.Index, lib.Cpus.Select(c => c.Index));
            cpu.RankOf = lib.Cpus.Count;
            cpu.Tier = cpuPerf.Index >= 85 ? "top" : cpuPerf.Index >= 65 ? "high" : cpuPerf.Index >= 45 ? "mid" : "entry";
        }
        if (bench != null)
        {
            var t = bench.Thermals;
            Check(cpu, bench.Throttling is not (ThrottleVerdict.Detected or ThrottleVerdict.PossibleThermal or ThrottleVerdict.PossiblePower),
                Loc.T("score.cpu.throttleOk"), Loc.T("score.cpu.throttle"), bench.Throttling == ThrottleVerdict.Detected ? 25 : 12);
            if (t.CpuTempMaxC is { } ct)
                Check(cpu, ct < 90, Loc.T("score.cpu.tempOk", F(ct)), Loc.T("score.cpu.temp", F(ct)), ct >= 95 ? 15 : 8);
            if (bench.Get("cpu.sustainedRatio")?.Samples.FirstOrDefault() is { } ratio and > 0)
                Check(cpu, ratio >= 93, Loc.T("score.cpu.sustainedOk", F(ratio)), Loc.T("score.cpu.sustained", F(ratio)), 10);
        }
        else cpu.Checks.Add(new ScoreCheck { Ok = true, Text = Loc.T("score.needBench") });
        if (inc.Any(i => i.Kind == "cpuHot")) Check(cpu, false, "", Loc.T("score.cpu.hotIncident", inc.Count(i => i.Kind == "cpuHot")), 10);
        if (ev.Any(e => e.Kind == "whea")) Check(cpu, false, "", Loc.T("score.cpu.whea", ev.Count(e => e.Kind == "whea")), 20);

        // ---- graphics card
        var g = p.PrimaryGpu;
        var gpu = new ComponentScore { Key = "Gpu", Model = g?.Name ?? "—" };
        var (gpuPerf, _) = lib.MatchGpu(g?.Name, p.Cpu.Name);
        if (gpuPerf != null)
        {
            gpu.Rank = RankAmong(gpuPerf.Index, lib.Gpus.Select(x => x.Index));
            gpu.RankOf = lib.Gpus.Count;
            gpu.Tier = gpuPerf.Index >= 75 ? "top" : gpuPerf.Index >= 45 ? "high" : gpuPerf.Index >= 22 ? "mid" : "entry";
        }
        if (g != null)
        {
            // Only the width is judged: NVIDIA and AMD cards lower the link speed (PCIe generation) when idle to save power.
            if (g.PcieCurrentWidth is { } cw && g.PcieMaxWidth is { } mw)
                Check(gpu, cw >= mw, Loc.T("score.gpu.linkOk", g.PcieMaxGen ?? 0, cw), Loc.T("score.gpu.link", g.PcieCurrentGen ?? 0, cw, g.PcieMaxGen ?? 0, mw), 20);
            if (g.ResizableBar != ResizableBarState.Unknown)
                Check(gpu, g.ResizableBar == ResizableBarState.Enabled, Loc.T("score.gpu.rebarOk"), Loc.T("score.gpu.rebar"), 4);
            if (g.DriverDate is { } dd)
                Check(gpu, DateTime.Now - dd < TimeSpan.FromDays(240), Loc.T("score.gpu.driverOk", dd.ToString("d", CultureInfo.CurrentCulture)),
                      Loc.T("score.gpu.driver", dd.ToString("d", CultureInfo.CurrentCulture)), 5);
        }
        if (bench?.Thermals.GpuTempMaxC is { } gt) Check(gpu, gt < 84, Loc.T("score.gpu.tempOk", F(gt)), Loc.T("score.gpu.temp", F(gt)), gt >= 88 ? 15 : 7);
        var tdr = ev.Count(e => e.Kind is "gpuReset" or "liveKernel");
        Check(gpu, tdr == 0, Loc.T("score.gpu.tdrOk"), Loc.T("score.gpu.tdr", tdr), Math.Min(30, 10 * tdr));
        if (inc.Any(i => i.Kind == "vramFull")) Check(gpu, false, "", Loc.T("score.gpu.vramFull"), 8);

        // ---- memory
        var m = p.Memory;
        var gb = m.TotalBytes / 1073741824.0;
        var mem = new ComponentScore
        {
            Key = "Memory", Model = $"{Math.Round(gb):0} Go {m.Type} {(m.ConfiguredSpeedMts is { } ms ? ms + " MT/s" : "")}".Trim(),
            Tier = gb < 12 ? "low" : gb < 24 ? "ok" : gb < 48 ? "comfortable" : "large",
            Rank = gb < 12 ? 20 : gb < 24 ? 50 : gb < 48 ? 80 : 95, RankOf = 0,
        };
        if (m.Xmp != XmpState.Unknown && m.Xmp != XmpState.NotApplicable)
            Check(mem, m.Xmp == XmpState.LikelyEnabled, Loc.T("score.mem.xmpOk"), Loc.T("score.mem.xmp"), 25);
        if (m.Channels != ChannelMode.Unknown)
            Check(mem, m.Channels != ChannelMode.Single, Loc.T("score.mem.dualOk"), Loc.T("score.mem.single"), 20);
        var lowMem = ev.Count(e => e.Kind == "lowMemory") + inc.Count(i => i.Kind == "ramFull");
        Check(mem, lowMem == 0, Loc.T("score.mem.enoughOk"), Loc.T("score.mem.notEnough", lowMem), Math.Min(30, 10 + 5 * lowMem));

        // ---- storage
        var sys = p.Storage.FirstOrDefault(d => d.IsSystemDisk) ?? p.Storage.FirstOrDefault();
        var sto = new ComponentScore { Key = "Storage", Model = sys?.FriendlyName ?? "—" };
        if (sys != null)
        {
            var nvme = sys.Bus?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true;
            var link = nvme && links.Count == 1 ? links[0] : null;
            sto.Tier = sys.Media == MediaKind.Hdd ? "hdd" : !nvme ? "sata" : link?.CurrentGen >= 4 ? "nvme4" : "nvme";
            sto.Rank = sto.Tier switch { "hdd" => 10, "sata" => 45, "nvme" => 70, _ => 90 };
            if (sys.Health != null) Check(sto, IsHealthy(sys.Health), Loc.T("score.sto.healthOk"), Loc.T("score.sto.health", sys.Health), 40);
            if (sys.WearPercent is { } w) Check(sto, w < 70, Loc.T("score.sto.wearOk", w), Loc.T("score.sto.wear", w), w >= 90 ? 30 : 15);
            if (sys.ReadErrorsUncorrected is { } re) Check(sto, re == 0, Loc.T("score.sto.errorsOk"), Loc.T("score.sto.errors", re), 30);
            var vol = sys.Volumes.FirstOrDefault(v => v.IsSystem) ?? sys.Volumes.FirstOrDefault();
            if (vol != null) Check(sto, vol.FreePercent >= 12, Loc.T("score.sto.spaceOk", F(vol.FreePercent)), Loc.T("score.sto.space", F(vol.FreePercent)), 12);
            if (link != null && link.Downgraded) Check(sto, false, "", Loc.T("score.sto.link", link.CurrentGen ?? 0, link.CurrentWidth ?? 0, link.MaxGen ?? 0, link.MaxWidth ?? 0), 12);
        }
        var disk = ev.Count(e => e.Kind == "diskError");
        Check(sto, disk == 0, Loc.T("score.sto.logOk"), Loc.T("score.sto.log", disk), Math.Min(30, 6 * disk));

        // ---- Windows stability
        var win = new ComponentScore { Key = "System", Model = (p.Os.ProductName + " " + p.Os.DisplayVersion).Trim(), Tier = "na" };
        var bsod = ev.Count(e => e.Kind == "bugcheck");
        var shut = ev.Count(e => e.Kind == "unexpectedShutdown");
        Check(win, bsod == 0, Loc.T("score.sys.bsodOk"), Loc.T("score.sys.bsod", bsod), Math.Min(50, 25 * bsod));
        Check(win, shut <= bsod, Loc.T("score.sys.shutdownOk"), Loc.T("score.sys.shutdown", shut - bsod), Math.Min(20, 10 * Math.Max(0, shut - bsod)));
        var crashes = ev.Count(e => e.Kind is "appCrash" or "appHang");
        Check(win, crashes < 3, Loc.T("score.sys.crashesOk"), Loc.T("score.sys.crashes", crashes), Math.Min(15, crashes));
        if (bench?.Get("sys.wakeP99") is { Measured: true } wake)
            Check(win, wake.Median < 500, Loc.T("score.sys.latencyOk", F(wake.Median)), Loc.T("score.sys.latency", F(wake.Median)), wake.Median >= 2000 ? 12 : 6);

        s.Components.AddRange(new[] { cpu, gpu, mem, sto, win });
        foreach (var c in s.Components) c.Health = Math.Clamp(100 - c.Checks.Sum(x => x.Ok ? 0 : x.Penalty), 0, 100);
        // Class of the PC: graphics card and processor weigh the most for games.
        var weights = new (ComponentScore c, double w)[] { (gpu, 0.45), (cpu, 0.30), (mem, 0.15), (sto, 0.10) };
        // Without the graphics card and the processor in the table, a class built on memory and storage alone would mislead.
        var known = weights.Where(x => x.c.Rank != null).ToList();
        s.Power = gpu.Rank == null || cpu.Rank == null ? null : (int)Math.Round(known.Sum(x => x.c.Rank!.Value * x.w) / known.Sum(x => x.w));
        s.Health = (int)Math.Round(s.Components.Average(c => c.Health) * 0.6 + s.Components.Min(c => c.Health) * 0.4);
        return s;
    }

    private static void Check(ComponentScore c, bool ok, string okText, string koText, int penalty) =>
        c.Checks.Add(new ScoreCheck { Ok = ok, Text = ok ? okText : koText, Penalty = ok ? 0 : penalty });

    /// <summary>Percentage of the known models with a lower index (ties count half).</summary>
    public static int RankAmong(double index, IEnumerable<double> all)
    {
        var list = all.ToList();
        if (list.Count == 0) return 0;
        var below = list.Count(x => x < index) + 0.5 * list.Count(x => Math.Abs(x - index) < 1e-9);
        return (int)Math.Round(100.0 * below / list.Count);
    }

    // ================================================================== problems
    public static List<ProblemItem> Problems(IReadOnlyList<StabilityEvent> events, IReadOnlyList<Incident> incidents, int days)
    {
        var since = DateTime.Now.AddDays(-days);
        var items = new List<ProblemItem>();
        foreach (var grp in events.Where(e => e.Time >= since).GroupBy(e => e.Kind + "|" + (e.Kind is "appCrash" or "appHang" or "lowMemory" ? e.Detail.ToLowerInvariant() : e.Code)))
        {
            var e = grp.OrderByDescending(x => x.Time).First();
            items.Add(FromEvent(e, grp.Count()));
        }
        foreach (var grp in incidents.Where(i => i.Time >= since).GroupBy(i => i.Kind))
        {
            var i = grp.OrderByDescending(x => x.Time).First();
            items.Add(new ProblemItem
            {
                Time = i.Time, Kind = i.Kind, Count = grp.Count(), Level = i.Kind is "cpuHot" or "gpuHot" ? "Danger" : "Warning",
                Icon = i.Kind is "cpuHot" or "gpuHot" ? "Icon.Thermo" : "Icon.Ram",
                Title = Loc.T("problem." + i.Kind + ".title", i.Value?.ToString("0", CultureInfo.CurrentCulture) ?? "—", i.Process ?? "—"),
                Cause = Loc.T("problem." + i.Kind + ".cause"), Fix = Loc.T("problem." + i.Kind + ".fix"),
                ActionId = i.Kind switch { "ramFull" => "nav:optimization", "vramFull" => "nav:cities2", _ => "nav:benchmark" },
                ActionLabel = Loc.T("problem." + i.Kind + ".action"),
            });
        }
        return items.OrderByDescending(x => x.Level == "Danger").ThenByDescending(x => x.Time).ToList();
    }

    private static ProblemItem FromEvent(StabilityEvent e, int count)
    {
        var p = new ProblemItem { Time = e.Time, Kind = e.Kind, Count = count };
        switch (e.Kind)
        {
            case "bugcheck":
            {
                var cause = StabilityScanner.CauseKey(e.Code);
                p.Level = "Danger"; p.Icon = "Icon.XCircle";
                p.Title = Loc.T("problem.bugcheck.title", e.Code ?? "?");
                p.Cause = Loc.T("detective.stab.cause." + cause);
                p.Fix = Loc.T("problem.bugcheck.fix." + (cause is "memory" or "gpu" or "driver" or "storage" or "cpuOc" or "whea" ? cause : "unknown"));
                (p.ActionId, p.ActionLabel) = cause switch
                {
                    "memory" => ("run:mdsched", Loc.T("problem.action.memtest")),
                    "gpu" or "driver" => ("nav:drivers", Loc.T("problem.action.drivers")),
                    "storage" => ("health:storage", Loc.T("problem.action.storage")),
                    "cpuOc" or "whea" => ("nav:overclock", Loc.T("problem.action.overclock")),
                    _ => ((string?)null, (string?)null),
                };
                break;
            }
            case "unexpectedShutdown":
                p.Level = "Warning"; p.Icon = "Icon.Power";
                p.Title = Loc.T("problem.shutdown.title"); p.Cause = Loc.T("problem.shutdown.cause"); p.Fix = Loc.T("problem.shutdown.fix");
                p.ActionId = "nav:benchmark"; p.ActionLabel = Loc.T("problem.action.temps");
                break;
            case "whea":
                p.Level = "Danger"; p.Icon = "Icon.Chip";
                p.Title = Loc.T("problem.whea.title"); p.Cause = Loc.T(e.Code == "19" ? "detective.stab.whea.cpu" : e.Code == "17" ? "detective.stab.whea.pcie" : "detective.stab.whea.generic");
                p.Fix = Loc.T("problem.whea.fix");
                p.ActionId = "nav:overclock"; p.ActionLabel = Loc.T("problem.action.overclock");
                break;
            case "gpuReset":
            case "liveKernel":
                p.Level = "Warning"; p.Icon = "Icon.Gpu";
                p.Title = Loc.T(e.Kind == "gpuReset" ? "problem.tdr.title" : "problem.liveKernel.title", e.Code ?? "");
                p.Cause = Loc.T("problem.tdr.cause"); p.Fix = Loc.T("problem.tdr.fix");
                p.ActionId = "nav:drivers"; p.ActionLabel = Loc.T("problem.action.drivers");
                break;
            case "appCrash":
            {
                p.Level = "Warning"; p.Icon = "Icon.XCircle";
                var module = (e.Code ?? "").ToLowerInvariant();
                var cause = module.StartsWith("nvwgf") || module.StartsWith("nvoglv") || module.StartsWith("atidxx") || module.StartsWith("amdxx") || module.StartsWith("igd") ? "gpuDriver"
                          : module is "unityplayer.dll" or "mono-2.0-bdwgc.dll" or "gameassembly.dll" ? "engine"
                          : module is "coreclr.dll" or "clr.dll" || e.Extra == "0xE0434352" ? "dotnet"
                          : e.Extra == "0xC0000005" ? "access"
                          : e.Extra == "0xC0000409" ? "buffer"
                          : "unknown";
                p.Title = Loc.T("problem.appCrash.title", e.Detail);
                p.Cause = Loc.T("problem.appCrash.cause." + cause, e.Code ?? "?", e.Extra ?? "?");
                p.Fix = Loc.T("problem.appCrash.fix." + cause);
                if (cause == "gpuDriver") { p.ActionId = "nav:drivers"; p.ActionLabel = Loc.T("problem.action.drivers"); }
                else if (e.Detail.StartsWith("Cities2", StringComparison.OrdinalIgnoreCase)) { p.ActionId = "nav:cities2"; p.ActionLabel = Loc.T("problem.action.cities2"); }
                break;
            }
            case "appHang":
                p.Level = "Info"; p.Icon = "Icon.Clock";
                p.Title = Loc.T("problem.appHang.title", e.Detail); p.Cause = Loc.T("problem.appHang.cause"); p.Fix = Loc.T("problem.appHang.fix");
                p.ActionId = "nav:detective"; p.ActionLabel = Loc.T("problem.action.detective");
                break;
            case "lowMemory":
                p.Level = "Danger"; p.Icon = "Icon.Ram";
                p.Title = Loc.T("problem.lowMemory.title");
                p.Cause = string.IsNullOrEmpty(e.Detail) ? Loc.T("problem.lowMemory.cause") : Loc.T("problem.lowMemory.causeProgram", e.Detail, e.Extra ?? "?");
                p.Fix = Loc.T("problem.lowMemory.fix");
                p.ActionId = "nav:optimization"; p.ActionLabel = Loc.T("problem.action.optimize");
                break;
            case "diskError":
                p.Level = "Danger"; p.Icon = "Icon.Disk";
                p.Title = Loc.T("problem.disk.title", e.Code ?? ""); p.Cause = Loc.T("problem.disk.cause"); p.Fix = Loc.T("problem.disk.fix");
                p.ActionId = "health:storage"; p.ActionLabel = Loc.T("problem.action.storage");
                break;
            case "memoryTest":
                p.Level = "Info"; p.Icon = "Icon.Ram";
                p.Title = Loc.T("problem.memoryTest.title"); p.Cause = e.Detail; p.Fix = Loc.T("problem.memoryTest.fix");
                break;
            default:
                p.Level = "Info"; p.Title = e.Kind; p.Cause = e.Detail;
                break;
        }
        return p;
    }

    // ================================================================== storage
    public static List<DiskHealth> Disks(MachineProfile p, IReadOnlyList<NvmeLink> links, FrameCore.HardwareDetection.SensorSnapshot? sensors, QuickBenchResult? bench)
    {
        var list = new List<DiskHealth>();
        var nvmeDisks = p.Storage.Count(d => d.Bus?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true);
        foreach (var d in p.Storage)
        {
            var nvme = d.Bus?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true;
            var h = new DiskHealth
            {
                Name = d.FriendlyName,
                Type = Loc.T("disk.type." + (d.Media == MediaKind.Hdd ? "hdd" : nvme ? "nvme" : d.Media == MediaKind.Ssd ? "sata" : "unknown")),
                Size = (d.SizeBytes / 1e9).ToString(d.SizeBytes >= 1e12 ? "0" : "0", CultureInfo.CurrentCulture) + " Go",
            };
            var vols = d.Volumes;
            if (vols.Count > 0)
            {
                var size = vols.Sum(v => v.SizeBytes); var free = vols.Sum(v => v.FreeBytes);
                h.FreePercent = size > 0 ? 100.0 * free / size : double.NaN;
                h.FreeText = Loc.T("disk.free", (free / 1e9).ToString("0", CultureInfo.CurrentCulture), F(h.FreePercent), string.Join(" ", vols.Select(v => v.Letter)));
                if (h.FreePercent < 10) h.Alerts.Add(Loc.T("disk.alert.space"));
            }
            // Health reported by Windows
            h.HealthKey = d.Health == null ? "Neutral" : IsHealthy(d.Health) ? "Success" : d.Health.Equals("Warning", StringComparison.OrdinalIgnoreCase) ? "Warning" : "Danger";
            h.HealthText = Loc.T("disk.health." + (d.Health ?? "Unknown").ToLowerInvariant());
            if (h.HealthKey == "Danger") h.Alerts.Add(Loc.T("disk.alert.health"));

            // Wear, data written, temperature: Windows counters first, then the drive's own sensors (LibreHardwareMonitor).
            var mine = sensors?.Readings.Where(r => r.HardwareType == "Storage" && NamesMatch(r.Hardware, d.FriendlyName)).ToList() ?? new();
            double? wear = d.WearPercent ?? mine.FirstOrDefault(r => r.Name.Equals("Percentage Used", StringComparison.OrdinalIgnoreCase))?.Value;
            var spare = mine.FirstOrDefault(r => r.Name.Equals("Available Spare", StringComparison.OrdinalIgnoreCase))?.Value;
            var spareThreshold = mine.FirstOrDefault(r => r.Name.Equals("Available Spare Threshold", StringComparison.OrdinalIgnoreCase))?.Value;
            var writtenGb = mine.FirstOrDefault(r => r.Type == "Data" && r.Name.Contains("Written", StringComparison.OrdinalIgnoreCase))?.Value;
            var temp = d.TemperatureC ?? (int?)mine.FirstOrDefault(r => r.Type == "Temperature")?.Value;
            h.Wear = wear;
            h.WearText = wear is { } w ? Loc.T("disk.wear", F(w)) : Loc.T(d.Media == MediaKind.Hdd ? "disk.wear.hdd" : "disk.wear.unknown");
            if (writtenGb is { } wg)
                h.WrittenText = Loc.T("disk.written", wg >= 1000 ? (wg / 1000).ToString("0.0", CultureInfo.CurrentCulture) + " To" : wg.ToString("0", CultureInfo.CurrentCulture) + " Go");
            if (wear is { } w2 && w2 >= 1 && writtenGb is { } wgb && wgb > 0)
            {
                var lifeTb = wgb / 1000 / (w2 / 100);
                var leftTb = Math.Max(0, lifeTb - wgb / 1000);
                h.LifeText = d.PowerOnHours is { } hours && hours > 100
                    ? Loc.T("disk.life.hours", (lifeTb).ToString("0", CultureInfo.CurrentCulture), leftTb.ToString("0", CultureInfo.CurrentCulture),
                            Math.Round(hours * (100 - w2) / w2 / (6 * 365.0), 0).ToString("0", CultureInfo.CurrentCulture))
                    : Loc.T("disk.life", lifeTb.ToString("0", CultureInfo.CurrentCulture), leftTb.ToString("0", CultureInfo.CurrentCulture));
            }
            else if (wear is { } w3 && w3 < 1) h.LifeText = Loc.T("disk.life.new");
            if (wear is >= 90) h.Alerts.Add(Loc.T("disk.alert.wear90"));
            else if (wear is >= 70) h.Alerts.Add(Loc.T("disk.alert.wear70"));
            if (spare is { } sp && spareThreshold is { } st && sp <= st) h.Alerts.Add(Loc.T("disk.alert.spare", F(sp)));
            if (temp is { } t)
            {
                h.TempText = Loc.T("disk.temp", t);
                if (t >= 70) h.Alerts.Add(Loc.T("disk.alert.temp", t));
            }
            h.ErrorsText = d.ReadErrorsUncorrected is { } re ? (re == 0 ? Loc.T("disk.errors.none") : Loc.T("disk.errors", re)) : "";
            if (d.ReadErrorsUncorrected is > 0) h.Alerts.Add(Loc.T("disk.alert.errors"));

            // PCI Express link (NVMe): only matched when there is no doubt (one NVMe drive, one NVMe controller).
            if (nvme)
            {
                var link = nvmeDisks == 1 && links.Count == 1 ? links[0] : null;
                if (link?.CurrentGen != null)
                {
                    h.LinkKey = link.Downgraded ? "Warning" : "Success";
                    h.LinkText = link.Downgraded
                        ? Loc.T("disk.link.down", link.CurrentGen, link.CurrentWidth ?? 0, link.MaxGen ?? 0, link.MaxWidth ?? 0, F(link.CurrentGBs ?? 0, "0.0"), F(link.MaxGBs ?? 0, "0.0"))
                        : Loc.T("disk.link.ok", link.CurrentGen, link.CurrentWidth ?? 0, F(link.CurrentGBs ?? 0, "0.0"));
                    if (link.Downgraded) h.Alerts.Add(Loc.T("disk.alert.link"));
                }
                else if (links.Count(l => l.CurrentGen != null) > 1)
                    h.LinkText = Loc.T("disk.link.several", links.Count, string.Join(" ; ", links.Where(l => l.CurrentGen != null).Select(l =>
                        $"PCIe {l.CurrentGen}.0 x{l.CurrentWidth}" + (l.Downgraded ? " (" + Loc.T("disk.link.max", l.MaxGen ?? 0, l.MaxWidth ?? 0) + ")" : ""))));
                else h.LinkText = Loc.T("disk.link.unknown");
            }
            else if (d.Media == MediaKind.Ssd) { h.LinkText = Loc.T("disk.link.sata"); h.LinkKey = "Neutral"; }
            else if (d.Media == MediaKind.Hdd) { h.LinkText = Loc.T("disk.link.hdd"); h.LinkKey = "Neutral"; }
            else { h.LinkText = Loc.T("disk.link.none"); h.LinkKey = "Neutral"; }

            // Measured speed (benchmark file is written on the system drive).
            if (d.IsSystemDisk && bench?.Get("disk.seqRead") is { Measured: true } rd)
                h.SpeedText = Loc.T("disk.speed", F(rd.Median), bench.Get("disk.seqWrite") is { Measured: true } wr ? F(wr.Median) : "—");
            list.Add(h);
        }
        return list;
    }

    private static bool IsHealthy(string health) => health.Equals("Healthy", StringComparison.OrdinalIgnoreCase) || health.Equals("OK", StringComparison.OrdinalIgnoreCase);

    private static bool NamesMatch(string a, string b)
    {
        string N(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var x = N(a); var y = N(b);
        return x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
    }

    // ================================================================== upgrades
    public static List<UpgradeAdvice> Upgrades(MachineProfile p, GameLibrary lib, HealthSummary score, IReadOnlyList<StabilityEvent> events,
                                               IReadOnlyList<Incident> incidents, IReadOnlyList<NvmeLink> links, QuickBenchResult? bench)
    {
        var list = new List<UpgradeAdvice>();
        var since = DateTime.Now.AddDays(-60);
        var ramPressure = events.Count(e => e.Kind == "lowMemory" && e.Time >= since) + incidents.Count(i => i.Kind == "ramFull" && i.Time >= since);
        var vramPressure = incidents.Count(i => i.Kind == "vramFull" && i.Time >= since);
        var m = p.Memory;
        var gb = m.TotalBytes / 1073741824.0;
        var type = m.Type ?? "DDR";

        // Free first: settings that unlock what is already paid for.
        if (m.Xmp == XmpState.LikelyDisabled)
            list.Add(new UpgradeAdvice { Component = "Memory", Budget = "free", Impact = 70, Key = "xmp", Title = Loc.T("upgrade.xmp.title"), Why = Loc.T("upgrade.xmp.why", m.ConfiguredSpeedMts ?? 0), Gain = Loc.T("upgrade.xmp.gain") });
        var g = p.PrimaryGpu;
        if (g?.PcieCurrentWidth is { } cw && g.PcieMaxWidth is { } mw && cw < mw)
            list.Add(new UpgradeAdvice { Component = "Gpu", Budget = "free", Impact = 60, Key = "gpuSlot", Title = Loc.T("upgrade.gpuSlot.title"), Why = Loc.T("upgrade.gpuSlot.why", cw, mw), Gain = Loc.T("upgrade.gpuSlot.gain") });
        var sysDisk = p.Storage.FirstOrDefault(d => d.IsSystemDisk);
        var link = links.Count == 1 ? links[0] : null;
        if (link is { Downgraded: true } && sysDisk?.Bus?.Contains("NVMe", StringComparison.OrdinalIgnoreCase) == true)
            list.Add(new UpgradeAdvice { Component = "Storage", Budget = "free", Impact = 25, Key = "m2slot", Title = Loc.T("upgrade.m2slot.title"), Why = Loc.T("upgrade.m2slot.why", link.CurrentGen ?? 0, link.CurrentWidth ?? 0, link.MaxGen ?? 0, link.MaxWidth ?? 0), Gain = Loc.T("upgrade.m2slot.gain") });
        if (bench != null && (bench.Throttling is ThrottleVerdict.Detected or ThrottleVerdict.PossibleThermal || bench.Thermals.CpuTempMaxC is >= 92))
            list.Add(new UpgradeAdvice { Component = "Cpu", Budget = "small", Impact = 45, Key = "cooling", Title = Loc.T("upgrade.cooling.title"), Why = Loc.T("upgrade.cooling.why", F(bench.Thermals.CpuTempMaxC ?? 0)), Gain = Loc.T("upgrade.cooling.gain") });

        // Memory
        if (m.Channels == ChannelMode.Single)
            list.Add(new UpgradeAdvice { Component = "Memory", Budget = "small", Impact = 65, Key = "dual", Title = Loc.T("upgrade.dual.title"), Why = Loc.T("upgrade.dual.why"), Gain = Loc.T("upgrade.dual.gain") });
        if (gb < 12)
            list.Add(new UpgradeAdvice { Component = "Memory", Budget = "small", Impact = 85, Key = "ram16", Title = Loc.T("upgrade.ram16.title", type), Why = Loc.T("upgrade.ram16.why", F(gb)), Gain = Loc.T("upgrade.ram16.gain") });
        else if (gb < 24 && ramPressure > 0)
            list.Add(new UpgradeAdvice { Component = "Memory", Budget = "small", Impact = 80, Key = "ram32", Title = Loc.T("upgrade.ram32.title", type, m.ConfiguredSpeedMts?.ToString(CultureInfo.CurrentCulture) ?? "—"), Why = Loc.T("upgrade.ram32.why", ramPressure), Gain = Loc.T("upgrade.ram32.gain") });

        // Balance between graphics card and processor (indices of the reference table).
        var (gpuPerf, _) = lib.MatchGpu(g?.Name, p.Cpu.Name);
        var (cpuPerf, _) = lib.MatchCpu(p.Cpu.Name);
        if (gpuPerf != null && cpuPerf != null)
        {
            // Balanced reference: RTX 4070 (50) with a Ryzen 7 7800X3D (89) → ratio ≈ 0.56.
            var ratio = gpuPerf.Index / cpuPerf.Index / (GameLibrary.ReferenceGpuIndex / GameLibrary.ReferenceCpuIndex);
            if (ratio < 0.6)
            {
                var targets = lib.Gpus.Where(x => !x.Name.EndsWith("Laptop") && x.Index >= gpuPerf.Index * 1.6 && x.Index <= gpuPerf.Index * 2.4 && x.VramGb >= 12)
                                      .OrderBy(x => x.Index).Take(3).Select(x => x.Name).ToList();
                list.Add(new UpgradeAdvice
                {
                    Component = "Gpu", Budget = "large", Impact = 75, Key = "gpu", Title = Loc.T("upgrade.gpu.title"),
                    Why = Loc.T("upgrade.gpu.why", gpuPerf.Name, cpuPerf.Name), Gain = Loc.T("upgrade.gpu.gain", targets.Count > 0 ? string.Join(", ", targets) : "—"),
                });
            }
            else if (ratio > 1.6)
            {
                var cpuSocket = p.Cpu.Socket ?? "";
                var same = cpuSocket.Contains("AM4", StringComparison.OrdinalIgnoreCase) ? "Ryzen 7 5700X3D" : cpuSocket.Contains("AM5", StringComparison.OrdinalIgnoreCase) ? "Ryzen 7 7800X3D / 9800X3D" : null;
                list.Add(new UpgradeAdvice
                {
                    Component = "Cpu", Budget = "medium", Impact = 70, Key = "cpu", Title = Loc.T("upgrade.cpu.title"),
                    Why = Loc.T("upgrade.cpu.why", cpuPerf.Name, gpuPerf.Name), Gain = same != null ? Loc.T("upgrade.cpu.gainSocket", same) : Loc.T("upgrade.cpu.gain"),
                });
            }
        }
        if (g?.DedicatedVramBytes is { } vram && vram < 10L * 1073741824 && vramPressure > 0 && list.All(a => a.Component != "Gpu" || a.Budget == "free"))
            list.Add(new UpgradeAdvice { Component = "Gpu", Budget = "large", Impact = 50, Key = "vram", Title = Loc.T("upgrade.vram.title"), Why = Loc.T("upgrade.vram.why", vramPressure), Gain = Loc.T("upgrade.vram.gain") });

        // Storage
        if (sysDisk?.Media == MediaKind.Hdd)
            list.Add(new UpgradeAdvice { Component = "Storage", Budget = "small", Impact = 90, Key = "ssd", Title = Loc.T("upgrade.ssd.title"), Why = Loc.T("upgrade.ssd.why"), Gain = Loc.T("upgrade.ssd.gain") });
        var vol = sysDisk?.Volumes.FirstOrDefault(v => v.IsSystem);
        if (vol != null && vol.FreePercent < 15)
            list.Add(new UpgradeAdvice { Component = "Storage", Budget = "small", Impact = 35, Key = "space", Title = Loc.T("upgrade.space.title"), Why = Loc.T("upgrade.space.why", F(vol.FreePercent)), Gain = Loc.T("upgrade.space.gain") });
        if (sysDisk?.WearPercent is >= 80)
            list.Add(new UpgradeAdvice { Component = "Storage", Budget = "small", Impact = 55, Key = "ssdWear", Title = Loc.T("upgrade.ssdWear.title"), Why = Loc.T("upgrade.ssdWear.why", sysDisk.WearPercent ?? 0), Gain = Loc.T("upgrade.ssdWear.gain") });

        // What to buy, what it involves, and whether it is THE limit of this PC.
        var ddr = (m.Type ?? "").Contains("DDR5", StringComparison.OrdinalIgnoreCase) ? "ddr5" : "ddr4";
        var socket = p.Cpu.Socket ?? "";
        var prices = UpgradePrices.Load().Groups;
        foreach (var a in list)
        {
            var key = a.Key switch { "vram" => "gpu", "space" or "ssdWear" => "ssd", var k => k };
            a.Kind = key switch
            {
                "cooling" => "cooling", "dual" or "ram32" => "ram32-" + ddr, "ram16" => ddr == "ddr4" ? "ram16-ddr4" : "ram32-ddr5", "gpu" => "gpu",
                "cpu" => socket.Contains("AM4", StringComparison.OrdinalIgnoreCase) ? "cpu-am4" : socket.Contains("AM5", StringComparison.OrdinalIgnoreCase) ? "cpu-am5" : null,
                "ssd" => "ssd", _ => null,
            };
            a.How = Loc.T("upgrade.how." + key, socket.Length > 0 ? socket : "—");
            a.Bottleneck = key is "gpu" or "cpu" || key == "ram16" || key == "ssd" && sysDisk?.Media == MediaKind.Hdd || key == "dual";
            if (a.Kind != null && prices.TryGetValue(a.Kind, out var refs)) a.Products = refs;
        }
        var order = list.OrderBy(a => a.Budget == "free" ? 0 : 1).ThenByDescending(a => a.Bottleneck).ThenByDescending(a => a.Impact).ToList();
        for (var i = 0; i < order.Count; i++) order[i].Rank = i + 1;
        // Only one thing can hold the PC back the most: the first bottleneck in the order; the others "also" do.
        if (order.FirstOrDefault(a => a.Bottleneck) is { } main) main.MainBottleneck = true;
        return order;
    }
}
