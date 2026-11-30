using FrameCore.Core.Localization;

namespace FrameCore.BenchmarkManager.Cities2;

/// <summary>What the express check knows about the PC right now (collected by the UI, pure input for the rules).</summary>
public sealed class Cs2Facts
{
    public double RamGb { get; set; }
    public int? RamSpeedMts { get; set; }
    /// <summary>Highest speed the sticks are rated for (XMP/EXPO or part number), when known.</summary>
    public int? RamRatedMts { get; set; }
    public bool? DualChannel { get; set; }
    public double? AvailableRamGb { get; set; }
    /// <summary>true = SSD, false = hard disk, null = unknown.</summary>
    public bool? GameOnSsd { get; set; }
    public double? GameDriveFreeGb { get; set; }
    public bool PagefileSized { get; set; }
    public bool GpuPreferenceSet { get; set; }
    public bool GameProfileOn { get; set; }
    public int WindowsTweaksApplied { get; set; }
    public int WindowsTweaksTotal { get; set; }
    public int? DriverAgeDays { get; set; }
    public bool Nvidia { get; set; }
    public int Mods { get; set; }
    public int Exceptions { get; set; }
    public bool GameFound { get; set; }
}

/// <summary>ok | warn | bad</summary>
public sealed record Cs2Check(string Id, string Status, string Title, string Value, string Advice, string? Action);

/// <summary>
/// Express check of everything that matters for Cities: Skylines II on this PC, from facts read in a second
/// (no measurement): memory, storage, page file, Windows and FrameCore settings, driver age, mods.
/// The score starts at 100: −16 per problem, −6 per point to improve.
/// </summary>
public static class Cs2Health
{
    private static string T(string k, params object[] a) => Loc.T("cs2.hc." + k, a);

    public static List<Cs2Check> Run(Cs2Facts f)
    {
        var c = new List<Cs2Check>();
        void Add(string id, string status, string value, string? action = null, params object[] adviceArgs) =>
            c.Add(new Cs2Check(id, status, T(id + ".title"), value, status == "ok" ? "" : T(id + ".advice", adviceArgs), action));

        var ram = f.RamGb.ToString("0");
        Add("ram", f.RamGb >= 31 ? "ok" : f.RamGb >= 15 ? (f.Mods >= 50 ? "warn" : "ok") : "bad", T("ram.value", ram), null, ram);
        if (f.DualChannel == false) Add("dual", "bad", T("dual.value"));
        if (f.RamSpeedMts is { } sp && f.RamRatedMts is { } rated && rated > sp + 150)
            Add("xmp", "bad", T("xmp.value", sp, rated), "nav:overclock", rated);
        else if (f.RamSpeedMts is { } s2 && s2 >= 2900) Add("xmp", "ok", T("xmp.value", s2, f.RamRatedMts ?? s2));
        if (f.AvailableRamGb is { } av)
            Add("free", av >= 8 ? "ok" : av >= 5 ? "warn" : "bad", T("free.value", av.ToString("0.0")), "ram");
        if (f.GameOnSsd is { } ssd) Add("disk", ssd ? "ok" : "bad", T(ssd ? "disk.ssd" : "disk.hdd"));
        if (f.GameDriveFreeGb is { } free)
            Add("space", free >= 30 ? "ok" : free >= 15 ? "warn" : "bad", T("space.value", free.ToString("0")));
        Add("pagefile", f.PagefileSized ? "ok" : f.RamGb < 31 ? "warn" : "ok", T(f.PagefileSized ? "pagefile.sized" : "pagefile.auto"), "act:pagefile");
        if (f.GameFound) Add("gpu", f.GpuPreferenceSet ? "ok" : "warn", T(f.GpuPreferenceSet ? "gpu.set" : "gpu.unset"), "act:gpu");
        Add("profile", f.GameProfileOn ? "ok" : "warn", T(f.GameProfileOn ? "profile.on" : "profile.off"), "act:profile");
        if (f.WindowsTweaksTotal > 0)
            Add("windows", f.WindowsTweaksApplied >= f.WindowsTweaksTotal ? "ok" : "warn", T("windows.value", f.WindowsTweaksApplied, f.WindowsTweaksTotal), "act:windows");
        if (f.DriverAgeDays is { } age)
            Add("driver", age <= 180 ? "ok" : "warn", T("driver.value", age), "nav:drivers");
        if (f.Mods > 0 || f.Exceptions > 0)
            Add("errors", f.Exceptions == 0 ? "ok" : f.Exceptions > 100 ? "bad" : "warn", T("errors.value", f.Exceptions), "mods");
        if (f.Mods > 0)
            Add("mods", f.Mods >= 150 ? "warn" : "ok", T("mods.value", f.Mods), "mods");
        return c.OrderBy(x => x.Status == "bad" ? 0 : x.Status == "warn" ? 1 : 2).ToList();
    }

    public static int Score(IEnumerable<Cs2Check> checks) =>
        Math.Clamp(100 - checks.Sum(x => x.Status == "bad" ? 16 : x.Status == "warn" ? 6 : 0), 0, 100);
}
