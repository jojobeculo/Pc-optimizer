using FrameCore.Core.Localization;

namespace FrameCore.BenchmarkManager.Cities2;

/// <summary>One second of a Cities: Skylines II session.</summary>
public sealed class Cs2Sample
{
    public double CpuTotal { get; set; }
    public double CpuMaxCore { get; set; }
    public double? GpuUtil { get; set; }
    public double? VramUsedGb { get; set; }
    public double RamUsedPercent { get; set; }
    public double CommitGb { get; set; }
    /// <summary>Pages read back from the page file per second (memory that did not fit in RAM).</summary>
    public double? PageReadsPerSec { get; set; }
    public double GameWorkingSetGb { get; set; }
}

public sealed class Cs2Session
{
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public double Seconds { get; set; }
    public double? AverageFps { get; set; }
    public double? Low1Fps { get; set; }
    public string? FrameError { get; set; }
    public List<Cs2Sample> Samples { get; set; } = new();
    public int NewExceptions { get; set; }
    public double RamTotalGb { get; set; }
    public double? VramTotalGb { get; set; }
    public List<Cs2Bottleneck> Bottlenecks { get; set; } = new();
    public string Label { get; set; } = "";
    /// <summary>Frames per second, second by second (from the captured frame times).</summary>
    public List<double> FpsPerSecond { get; set; } = new();
    /// <summary>Frames longer than 2.5 × the median and 50 ms (visible hitches).</summary>
    public int Stutters { get; set; }
    /// <summary>Share (%) of the seconds with a hitch where Windows was reading memory back from the page file.</summary>
    public double? StuttersDuringPaging { get; set; }
}

/// <summary>What limits the game, with a 0–100 score and the measured evidence.</summary>
public sealed class Cs2Bottleneck
{
    /// <summary>ram | cpu | gpu | vram | mods</summary>
    public string Kind { get; set; } = "";
    public double Score { get; set; }
    public string Evidence { get; set; } = "";
}

public static class Cs2SessionAnalyzer
{
    private static double Median(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? 0 : s[s.Count / 2]; }
    private static double Share(IEnumerable<Cs2Sample> s, Func<Cs2Sample, bool> p) { var l = s.ToList(); return l.Count == 0 ? 0 : 100.0 * l.Count(p) / l.Count; }

    /// <summary>
    /// Ranks the limits from what was measured while playing:
    /// RAM — memory nearly full and pages read back from the page file (the SSD stands in for missing RAM);
    /// CPU — the graphics card waits (low usage) while a core is saturated (simulation thread);
    /// GPU — the graphics card is busy all the time (graphics settings / resolution);
    /// VRAM — video memory full (textures, asset mods);
    /// mods — exceptions written during the session (each one costs time inside a frame).
    /// </summary>
    /// <summary>
    /// Frame times → FPS for each second and the seconds holding a hitch (frame longer than 2.5 × the median and 50 ms).
    /// The capture starts with the per-second samples, so second i of the frames lines up with sample i.
    /// </summary>
    public static (List<double> Fps, List<int> StutterSeconds, int Stutters) Timeline(IReadOnlyList<double> frameTimesMs)
    {
        var fps = new List<double>(); var stutterSeconds = new SortedSet<int>(); var stutters = 0;
        var valid = frameTimesMs.Where(f => f > 0 && f < 5000).ToList();
        if (valid.Count == 0) return (fps, new List<int>(), 0);
        var median = valid.OrderBy(x => x).ElementAt(valid.Count / 2);
        var limit = Math.Max(50, median * 2.5);
        double clock = 0; var frames = 0; var second = 0;
        foreach (var f in valid)
        {
            clock += f; frames++;
            if (f > limit) { stutters++; stutterSeconds.Add((int)(clock / 1000)); }
            while (clock >= (second + 1) * 1000.0) { fps.Add(frames); frames = 0; second++; }
        }
        return (fps, stutterSeconds.ToList(), stutters);
    }

    /// <summary>Share (%) of hitch seconds that fall within one second of heavy page-file reads (&gt; 300/s).</summary>
    public static double? StutterPagingOverlap(IReadOnlyList<int> stutterSeconds, IReadOnlyList<Cs2Sample> samples)
    {
        if (stutterSeconds.Count < 3 || samples.All(x => x.PageReadsPerSec == null)) return null;
        bool Paging(int i) => i >= 0 && i < samples.Count && samples[i].PageReadsPerSec > 300;
        return 100.0 * stutterSeconds.Count(sec => Paging(sec - 1) || Paging(sec) || Paging(sec + 1)) / stutterSeconds.Count;
    }

    public static List<Cs2Bottleneck> Analyze(Cs2Session s)
    {
        var list = new List<Cs2Bottleneck>();
        var x = s.Samples;
        if (x.Count < 5) return list;
        var ram = Median(x.Select(v => v.RamUsedPercent));
        var paging = x.Where(v => v.PageReadsPerSec != null).Select(v => v.PageReadsPerSec!.Value).ToList();
        var pageMed = paging.Count > 0 ? Median(paging) : 0;
        var pageHigh = paging.Count > 0 ? 100.0 * paging.Count(p => p > 200) / paging.Count : 0;
        var commitRatio = s.RamTotalGb > 0 ? Median(x.Select(v => v.CommitGb)) / s.RamTotalGb : 0;
        var ramScore = Math.Clamp((ram - 75) * 2.4, 0, 60) + Math.Clamp(pageHigh * 0.6, 0, 30) + (commitRatio > 1.1 ? 10 : 0);
        var ramEvidence = Loc.T("cs2.bn.ram", ram.ToString("0"), pageMed.ToString("0"), pageHigh.ToString("0"), (commitRatio * s.RamTotalGb).ToString("0.0"), s.RamTotalGb.ToString("0"));
        // Hitches that happen while memory is read back from the SSD are the clearest sign of missing RAM.
        if (s.StuttersDuringPaging is { } overlap && overlap >= 50)
        {
            ramScore += 15;
            ramEvidence += " · " + Loc.T("cs2.bn.ramStutter", overlap.ToString("0"));
        }
        list.Add(new Cs2Bottleneck { Kind = "ram", Score = Math.Min(100, ramScore), Evidence = ramEvidence });

        var gpuVals = x.Where(v => v.GpuUtil != null).Select(v => v.GpuUtil!.Value).ToList();
        var gpu = gpuVals.Count > 0 ? Median(gpuVals) : (double?)null;
        var core = Median(x.Select(v => v.CpuMaxCore));
        var cpuTotal = Median(x.Select(v => v.CpuTotal));
        if (gpu is { } g)
        {
            var cpuScore = Math.Clamp((90 - g) * 1.5, 0, 60) + Math.Clamp((core - 70) * 1.3, 0, 40);
            list.Add(new Cs2Bottleneck { Kind = "cpu", Score = cpuScore, Evidence = Loc.T("cs2.bn.cpu", g.ToString("0"), core.ToString("0"), cpuTotal.ToString("0")) });
            list.Add(new Cs2Bottleneck { Kind = "gpu", Score = Math.Clamp((g - 80) * 5, 0, 100), Evidence = Loc.T("cs2.bn.gpu", g.ToString("0")) });
        }
        else list.Add(new Cs2Bottleneck { Kind = "cpu", Score = Math.Clamp((core - 70) * 2, 0, 60), Evidence = Loc.T("cs2.bn.cpuNoGpu", core.ToString("0"), cpuTotal.ToString("0")) });

        var vram = x.Where(v => v.VramUsedGb != null).Select(v => v.VramUsedGb!.Value).ToList();
        if (vram.Count > 0 && s.VramTotalGb is > 0 and var vt)
        {
            var share = Median(vram) / vt * 100;
            list.Add(new Cs2Bottleneck { Kind = "vram", Score = Math.Clamp((share - 85) * 6, 0, 90), Evidence = Loc.T("cs2.bn.vram", Median(vram).ToString("0.0"), vt.ToString("0")) });
        }
        if (s.NewExceptions > 0)
            list.Add(new Cs2Bottleneck { Kind = "mods", Score = Math.Clamp(20 + Math.Log10(s.NewExceptions + 1) * 25, 0, 90), Evidence = Loc.T("cs2.bn.mods", s.NewExceptions) });
        return list.OrderByDescending(b => b.Score).ToList();
    }
}

/// <summary>Facts about the PC used to tailor the advice.</summary>
public sealed class Cs2Machine
{
    public double RamGb { get; set; }
    public int? RamSpeedMts { get; set; }
    public bool? DualChannel { get; set; }
    public int RamSticks { get; set; }
    public int? RamSlots { get; set; }
    public string GpuName { get; set; } = "";
    public double VramGb { get; set; }
    public bool Nvidia { get; set; }
    public string CpuName { get; set; } = "";
    public int ScreenHeight { get; set; } = 1080;
    public double RefreshHz { get; set; } = 60;
    public string? BoardBrand { get; set; }
    public double SystemFreeGb { get; set; }
}

/// <summary>An in-game setting with the value advised for this PC and what it costs (measured in a large city).</summary>
public sealed record Cs2Setting(string Section, string Name, string Value, string Why, int CostPercent = 0, bool Highlight = false);

public sealed class Cs2Advice
{
    /// <summary>ram | game | gpu | windows | bios | mods | gameplay | hardware</summary>
    public string Area { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>3 = big, 2 = medium, 1 = small.</summary>
    public int Impact { get; set; }
}

public static class Cs2Advisor
{
    /// <summary>
    /// Graphics preset for this PC (names as in the game's Options › Graphics). Costs come from measurements on game
    /// version 1.6 (Steam guide "Low FPS fix", 4K, large city): Shadows high −31 %, Volumetrics high −25 %, Level of
    /// detail high −25 %, Global illumination high −22 %, Depth of field −15 %, Terrain high −10 %, Ambient occlusion
    /// −9 %, Clouds high −8 %, Reflections −7 %, Fog −6 %, Water −1 %. "quality" keeps a medium look, "fluid" goes further.
    /// </summary>
    public static List<Cs2Setting> Preset(Cs2Machine m, string style)
    {
        var fluid = style == "fluid";
        var lowVram = m.VramGb is > 0 and <= 8.5;
        var dlss = m.Nvidia && System.Text.RegularExpressions.Regex.IsMatch(m.GpuName, @"RTX", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var hi = m.ScreenHeight >= 1400;
        string T(string k, params object[] a) => Loc.T("cs2.set." + k, a);
        return new List<Cs2Setting>
        {
            new("display", T("displayMode"), T("v.borderless"), T("w.displayMode")),
            new("display", T("vsync"), T("v.off"), T("w.vsync")),
            new("display", T("upscaling"), dlss ? (hi || fluid ? T("v.dlssBalanced") : T("v.dlssQuality")) : T("v.fsr", fluid ? 70 : 80), T(dlss ? "w.dlss" : "w.fsr"), 0, true),
            new("display", T("dynamicResolution"), dlss ? T("v.off") : T("v.on"), T(dlss ? "w.dynResOff" : "w.dynResOn")),
            new("quality", T("globalQuality"), T("v.custom"), T("w.custom")),
            new("advanced", T("globalIllumination"), T("v.disabled"), T("w.gi"), 22, true),
            new("advanced", T("volumetrics"), T("v.disabled"), T("w.volumetrics"), 25, true),
            new("advanced", T("shadows"), fluid ? T("v.low") : T("v.medium"), T("w.shadows"), 31, true),
            new("advanced", T("levelOfDetail"), fluid ? T("v.veryLow") : T("v.low"), T("w.lod"), 25, true),
            new("advanced", T("depthOfField"), T("v.disabled"), T("w.dof"), 15, true),
            new("advanced", T("motionBlur"), T("v.disabled"), T("w.motionBlur")),
            new("advanced", T("terrain"), T("v.medium"), T("w.terrain"), 10),
            new("advanced", T("ambientOcclusion"), fluid ? T("v.low") : T("v.medium"), T("w.ao"), 9),
            new("advanced", T("clouds"), T("v.low"), T("w.clouds"), 8),
            new("advanced", T("reflections"), fluid ? T("v.low") : T("v.medium"), T("w.reflections"), 7),
            new("advanced", T("fog"), T("v.enabled"), T("w.fog"), 6),
            new("advanced", T("water"), T("v.high"), T("w.water"), 1),
            new("advanced", T("antiAliasing"), dlss ? T("v.byDlss") : T("v.smaaLow"), T("w.aa"), 3),
            new("advanced", T("textures"), lowVram ? T("v.medium") : T("v.high"), T(lowVram ? "w.texturesLowVram" : "w.textures"), 0, lowVram),
            new("advanced", T("animation"), fluid ? T("v.low") : T("v.medium"), T("w.animation")),
        };
    }

    /// <summary>Everything that cannot be automated, ranked by expected effect for this PC and what was measured.</summary>
    public static List<Cs2Advice> Advise(Cs2Machine m, Cs2Inventory inv, IReadOnlyList<Cs2Bottleneck>? last)
    {
        var a = new List<Cs2Advice>();
        string T(string k, params object[] p) => Loc.T("cs2.adv." + k, p);
        var ramLimited = last?.FirstOrDefault(b => b.Kind == "ram")?.Score >= 40 || (m.RamGb < 24 && inv.Mods.Count >= 50);
        if (m.RamGb < 31)
            a.Add(new Cs2Advice { Area = "hardware", Impact = ramLimited ? 3 : 2, Title = T("ramUpgrade.title", m.RamGb.ToString("0")),
                Detail = T("ramUpgrade.detail", m.RamSpeedMts ?? 3200, m.RamSlots is { } s ? T("ramUpgrade.slots", m.RamSticks, s) : "") });
        if (m.DualChannel == false)
            a.Add(new Cs2Advice { Area = "hardware", Impact = 3, Title = T("single.title"), Detail = T("single.detail") });
        if (m.RamSpeedMts is { } sp && sp < 2900)
            a.Add(new Cs2Advice { Area = "bios", Impact = 3, Title = T("xmp.title", sp), Detail = T("xmp.detail") });
        a.Add(new Cs2Advice { Area = "gameplay", Impact = 3, Title = T("simSpeed.title"), Detail = T("simSpeed.detail") });
        a.Add(new Cs2Advice { Area = "mods", Impact = inv.Mods.Count >= 100 ? 3 : 2, Title = T("playset.title", inv.Mods.Count, (inv.ModsBytes / 1073741824.0).ToString("0.0")), Detail = T("playset.detail") });
        if (inv.Exceptions > 0)
            a.Add(new Cs2Advice { Area = "mods", Impact = inv.Exceptions > 100 ? 3 : 2, Title = T("exceptions.title", inv.Exceptions), Detail = T("exceptions.detail") });
        a.Add(new Cs2Advice { Area = "game", Impact = 2, Title = T("autosave.title"), Detail = T("autosave.detail") });
        if (m.Nvidia)
            a.Add(new Cs2Advice { Area = "gpu", Impact = 2, Title = T("nvidia.title"), Detail = T("nvidia.detail") });
        a.Add(new Cs2Advice { Area = "bios", Impact = 2, Title = T("pbo.title"), Detail = T("pbo.detail") });
        a.Add(new Cs2Advice { Area = "bios", Impact = 1, Title = T("rebar.title"), Detail = T("rebar.detail") });
        a.Add(new Cs2Advice { Area = "gameplay", Impact = 2, Title = T("cityDesign.title"), Detail = T("cityDesign.detail") });
        a.Add(new Cs2Advice { Area = "windows", Impact = 2, Title = T("closeApps.title"), Detail = T("closeApps.detail") });
        if (m.CpuName.Contains("5700X", StringComparison.OrdinalIgnoreCase) || m.CpuName.Contains("5600", StringComparison.OrdinalIgnoreCase) || m.CpuName.Contains("5800X", StringComparison.OrdinalIgnoreCase))
            a.Add(new Cs2Advice { Area = "hardware", Impact = 1, Title = T("x3d.title"), Detail = T("x3d.detail") });
        return a.OrderByDescending(x => x.Impact).ToList();
    }
}
