using FrameCore.BenchmarkManager.Cities2;
using FrameCore.Core.Localization;
using FrameCore.StorageManager;
using Xunit;

namespace FrameCore.Tests;

/// <summary>Cities: Skylines II page: mod inventory, log attribution, measured verdicts, advice for the user's PC.</summary>
public class Cities2Tests
{
    public Cities2Tests() => Repo.LoadLoc();

    private static string TempDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fc-cs2-" + Guid.NewGuid().ToString("N"))).FullName;

    private static void Write(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    /// <summary>The user's PC as described: Ryzen 7 5700X, RTX 4060 8 GB, 16 GB DDR4-3200 in two sticks, B550M DS3H.</summary>
    private static Cs2Machine UserPc() => new()
    {
        CpuName = "AMD Ryzen 7 5700X 8-Core Processor", RamGb = 16, RamSpeedMts = 3200, DualChannel = true, RamSticks = 2, RamSlots = 4,
        GpuName = "NVIDIA GeForce RTX 4060", VramGb = 8, Nvidia = true, ScreenHeight = 1080, RefreshHz = 144, BoardBrand = "Gigabyte",
    };

    [Fact]
    public void Mods_are_grouped_by_id_newest_version_kept_and_kind_detected()
    {
        var ud = TempDir();
        var sub = Path.Combine(ud, ".cache", "Mods", "mods_subscribed");
        Write(Path.Combine(sub, "75426_3", "TrafficMod.dll"), 4000);
        Write(Path.Combine(sub, "75426_5", "TrafficMod.dll"), 5000);
        Write(Path.Combine(sub, "75426_5", "0Harmony.dll"), 9000);
        Directory.SetLastWriteTimeUtc(Path.Combine(sub, "75426_3"), DateTime.UtcNow.AddDays(-30));
        Write(Path.Combine(sub, "80001_1", "Assets", "tower.cok"), 120_000);
        Write(Path.Combine(sub, "80001_1", "thumb.png"), 1000);
        Write(Path.Combine(ud, "Mods", "MyLocal", "MyLocal.dll"), 300);

        var mods = Cs2Scanner.ScanMods(ud);

        Assert.Equal(3, mods.Count);
        Assert.Equal("80001", mods[0].Id); // biggest first
        Assert.True(mods[0].HasAssets);
        Assert.False(mods[0].HasCode);
        Assert.Equal("#80001", mods[0].Name);
        var traffic = mods.Single(m => m.Id == "75426");
        Assert.Equal("TrafficMod", traffic.Name); // the Harmony library is never taken for the mod's name
        Assert.True(traffic.HasCode);
        Assert.Equal(1, traffic.DuplicateVersions);
        Assert.EndsWith("75426_5", traffic.Folder);
        Assert.Equal(14000, traffic.SizeBytes);
        Assert.True(mods.Single(m => m.Id == "MyLocal").Local);
    }

    [Fact]
    public void Exceptions_are_attributed_to_the_mod_named_in_the_stack_trace()
    {
        var mods = new List<Cs2Mod>
        {
            new() { Id = "75426", Name = "TrafficMod", HasCode = true },
            new() { Id = "90000", Name = "BetterBulldozer", HasCode = true },
        };
        var log = string.Join('\n',
            "[2026-11-29 20:01:00] [ERROR] NullReferenceException: Object reference not set",
            "  at Game.Simulation.Foo.Update () [0x00010]",
            "  at TrafficMod.Systems.LaneSystem.OnUpdate () in C:/Users/x/AppData/LocalLow/Colossal Order/Cities Skylines II/.cache/Mods/mods_subscribed/75426_5/TrafficMod.dll",
            "[2026-11-29 20:01:01] [ERROR] InvalidOperationException: Sequence contains no elements",
            "  at BetterBulldozer.Tools.BulldozeTool.Apply ()",
            "[2026-11-29 20:01:02] [ERROR] NullReferenceException: Object reference not set",
            "  at TrafficMod.Systems.LaneSystem.OnUpdate ()",
            "[2026-11-29 20:01:03] [ERROR] IndexOutOfRangeException: Index was outside the bounds",
            "  at Game.Rendering.Bar.Run ()");

        var (count, issues) = Cs2Scanner.AnalyzeLogText(log, mods);

        Assert.Equal(4, count);
        Assert.Equal("TrafficMod", issues[0].Source);
        Assert.Equal(2, issues[0].Count);
        Assert.Equal("75426", issues[0].ModId);
        Assert.Contains(issues, i => i.Source == "BetterBulldozer" && i.Count == 1);
        Assert.Contains(issues, i => i.Source == "game" && i.Count == 1);
    }

    [Fact]
    public void Inventory_counts_saves_settings_and_recent_log_errors()
    {
        var ud = TempDir();
        Write(Path.Combine(ud, "Saves", "abc", "MyCity.cok"), 50_000);
        File.WriteAllText(Path.Combine(ud, "Settings.coc"), "Graphics { }");
        File.WriteAllText(Path.Combine(ud, "Player.log"), "x\nArgumentException: bad\n  at Game.X ()\n");
        var inv = Cs2Scanner.Scan(Array.Empty<string>(), ud);
        Assert.True(inv.Install.UserDataExists);
        Assert.Equal(1, inv.Saves);
        Assert.Equal(50_000, inv.SavesBytes);
        Assert.NotNull(inv.SettingsModified);
        Assert.Equal(1, inv.Exceptions);
    }

    private static Cs2Session Session(double ram, double pageReads, double? gpu, double core, int exceptions = 0, double? vramUsed = null)
    {
        var s = new Cs2Session { RamTotalGb = 16, VramTotalGb = 8, NewExceptions = exceptions };
        for (var i = 0; i < 60; i++)
            s.Samples.Add(new Cs2Sample { RamUsedPercent = ram, PageReadsPerSec = pageReads, GpuUtil = gpu, CpuMaxCore = core, CpuTotal = core / 2, CommitGb = ram / 100 * 16 * 1.3, VramUsedGb = vramUsed });
        return s;
    }

    [Fact]
    public void Full_ram_with_page_file_reads_is_named_as_the_main_limit()
    {
        var b = Cs2SessionAnalyzer.Analyze(Session(ram: 95, pageReads: 900, gpu: 55, core: 72));
        Assert.Equal("ram", b[0].Kind);
        Assert.True(b[0].Score >= 80);
        Assert.Contains("95", b[0].Evidence);
    }

    [Fact]
    public void A_waiting_graphics_card_and_a_saturated_core_mean_the_cpu_limits()
    {
        var b = Cs2SessionAnalyzer.Analyze(Session(ram: 65, pageReads: 0, gpu: 45, core: 98));
        Assert.Equal("cpu", b[0].Kind);
        Assert.Equal(0, b.Single(x => x.Kind == "ram").Score);
        Assert.Equal(0, b.Single(x => x.Kind == "gpu").Score);
    }

    [Fact]
    public void A_busy_graphics_card_means_settings_matter_and_full_vram_is_reported()
    {
        var b = Cs2SessionAnalyzer.Analyze(Session(ram: 60, pageReads: 0, gpu: 99, core: 55, vramUsed: 7.9));
        Assert.Contains(b.Take(2), x => x.Kind == "gpu");
        Assert.True(b.Single(x => x.Kind == "vram").Score > 50);
    }

    [Fact]
    public void Mod_errors_count_and_too_short_sessions_give_no_verdict()
    {
        var b = Cs2SessionAnalyzer.Analyze(Session(ram: 60, pageReads: 0, gpu: 70, core: 60, exceptions: 5000));
        Assert.Equal("mods", b[0].Kind);
        var shortSession = Session(90, 900, 50, 90);
        shortSession.Samples.RemoveRange(0, 57);
        Assert.Empty(Cs2SessionAnalyzer.Analyze(shortSession));
    }

    [Fact]
    public void Preset_for_the_users_pc_uses_dlss_and_spares_the_8_gb_of_vram()
    {
        var q = Cs2Advisor.Preset(UserPc(), "quality");
        string V(List<Cs2Setting> p, string key) => p.Single(s => s.Name == Loc.T("cs2.set." + key)).Value;
        Assert.Equal(Loc.T("cs2.set.v.dlssQuality"), V(q, "upscaling"));
        Assert.Equal(Loc.T("cs2.set.v.disabled"), V(q, "globalIllumination"));
        Assert.Equal(Loc.T("cs2.set.v.medium"), V(q, "shadows"));
        Assert.Equal(Loc.T("cs2.set.v.medium"), V(q, "textures"));
        Assert.Equal(Loc.T("cs2.set.v.off"), V(q, "vsync"));
        var f = Cs2Advisor.Preset(UserPc(), "fluid");
        Assert.Equal(Loc.T("cs2.set.v.dlssBalanced"), V(f, "upscaling"));
        Assert.Equal(Loc.T("cs2.set.v.low"), V(f, "shadows"));
        // The costliest options are highlighted and every highlighted option says why.
        Assert.All(q.Where(s => s.CostPercent >= 15), s => Assert.True(s.Highlight));
        Assert.All(q, s => Assert.False(string.IsNullOrWhiteSpace(s.Why)));
        var amd = UserPc(); amd.Nvidia = false; amd.GpuName = "AMD Radeon RX 7600";
        Assert.Equal(Loc.T("cs2.set.v.fsr", 80), V(Cs2Advisor.Preset(amd, "quality"), "upscaling"));
        Assert.Equal(Loc.T("cs2.set.v.on"), V(Cs2Advisor.Preset(amd, "quality"), "dynamicResolution"));
    }

    [Fact]
    public void Advice_for_16_gb_and_200_mods_puts_32_gb_first()
    {
        var inv = new Cs2Inventory { Mods = Enumerable.Range(1, 200).Select(i => new Cs2Mod { Id = i.ToString(), SizeBytes = 20_000_000 }).ToList(), Exceptions = 340 };
        var a = Cs2Advisor.Advise(UserPc(), inv, null);
        Assert.Equal("hardware", a[0].Area);
        Assert.Equal(3, a[0].Impact);
        Assert.Contains("32", a[0].Title);
        Assert.Contains(a, x => x.Area == "mods" && x.Title.Contains("340"));
        Assert.Contains(a, x => x.Title.Contains("5700X3D"));
        Assert.DoesNotContain(a, x => x.Title.Contains("XMP")); // already at 3200 MT/s
        var single = UserPc(); single.DualChannel = false; single.RamSpeedMts = 2133;
        var b = Cs2Advisor.Advise(single, inv, null);
        Assert.Contains(b, x => x.Area == "bios" && x.Impact == 3 && x.Title.Contains("2133"));
        Assert.Contains(b, x => x.Area == "hardware" && x.Impact == 3 && x != b.First(y => y.Title.Contains("32")));
        Assert.Equal(b.Select(x => x.Impact).OrderByDescending(x => x), b.Select(x => x.Impact));
    }

    [Theory]
    [InlineData(8, 16384, 32768)]
    [InlineData(16, 16384, 49152)]
    [InlineData(32, 32768, 65536)]
    [InlineData(128, 65536, 65536)]
    public void Page_file_size_follows_the_ram_within_bounds(double ram, int initial, int maximum)
    {
        var (i, m) = LargePagefileHandler.Sizes(ram);
        Assert.Equal(initial, i);
        Assert.Equal(maximum, m);
        Assert.True(i <= m);
    }

    private static (FrameCore.Core.Platform.InMemoryRegistry Reg, LargePagefileHandler H) Pagefile(string[]? initial, long freeGb = 500)
    {
        var reg = new FrameCore.Core.Platform.InMemoryRegistry();
        if (initial != null) reg.SetValue(LargePagefileHandler.KeyPath, LargePagefileHandler.ValueName, "MultiString", initial);
        return (reg, new LargePagefileHandler(reg, () => 15.9, _ => freeGb * 1073741824L, @"C:\"));
    }

    private static string[] PagingFiles(FrameCore.Core.Platform.InMemoryRegistry reg) =>
        (string[])reg.GetValue(LargePagefileHandler.KeyPath, LargePagefileHandler.ValueName)!.Data;

    private static readonly FrameCore.Core.Models.ActionDefinition PagefileAction = new() { Type = "handler", Name = "storage.pagefile.large" };

    [Fact]
    public void Automatic_page_file_becomes_a_fixed_size_one_and_comes_back_exactly()
    {
        var (reg, h) = Pagefile(new[] { @"?:\pagefile.sys" });
        Assert.False(h.Read(PagefileAction).Matches);
        var snap = h.Capture(PagefileAction);
        h.Apply(PagefileAction);
        Assert.Equal(new[] { @"C:\pagefile.sys 16384 49152" }, PagingFiles(reg));
        Assert.True(h.Read(PagefileAction).Matches);
        h.Restore(PagefileAction, snap);
        Assert.Equal(new[] { @"?:\pagefile.sys" }, PagingFiles(reg));
        Assert.True(h.Verify(PagefileAction, snap));
    }

    [Fact]
    public void A_page_file_on_another_drive_is_kept_and_restored_byte_for_byte()
    {
        // The configuration found on the Windows test machine: system-managed page file on D: only.
        var (reg, h) = Pagefile(new[] { @"D:\pagefile.sys 0 0" });
        var snap = h.Capture(PagefileAction);
        h.Apply(PagefileAction);
        Assert.Equal(new[] { @"C:\pagefile.sys 16384 49152", @"D:\pagefile.sys 0 0" }, PagingFiles(reg));
        h.Restore(PagefileAction, snap);
        Assert.Equal(new[] { @"D:\pagefile.sys 0 0" }, PagingFiles(reg));
        Assert.True(h.Verify(PagefileAction, snap));
    }

    [Fact]
    public void Missing_value_is_deleted_again_and_a_full_drive_changes_nothing()
    {
        var (reg, h) = Pagefile(null);
        var snap = h.Capture(PagefileAction);
        Assert.False(snap.Existed);
        h.Apply(PagefileAction);
        h.Restore(PagefileAction, snap);
        Assert.Null(reg.GetValue(LargePagefileHandler.KeyPath, LargePagefileHandler.ValueName));
        Assert.True(h.Verify(PagefileAction, snap));

        var (reg2, full) = Pagefile(new[] { @"?:\pagefile.sys" }, freeGb: 30);
        Assert.Throws<FrameCore.Core.Engine.NotApplicableException>(() => full.Apply(PagefileAction));
        Assert.Equal(new[] { @"?:\pagefile.sys" }, PagingFiles(reg2));
    }

    [Fact]
    public void Frame_times_give_fps_per_second_and_hitches_that_line_up_with_paging()
    {
        // 3 seconds at ~20 FPS (50 ms frames), a 400 ms hitch in second 3, then 2 seconds at 20 FPS.
        var frames = Enumerable.Repeat(50.0, 60).Concat(new[] { 400.0 }).Concat(Enumerable.Repeat(50.0, 52)).ToList();
        var (fps, stutterSeconds, stutters) = Cs2SessionAnalyzer.Timeline(frames);
        Assert.Equal(1, stutters);
        Assert.Equal(new[] { 3 }, stutterSeconds);
        Assert.Equal(20, fps[0]);
        Assert.True(fps.Count >= 5);

        var samples = Enumerable.Range(0, 10).Select(i => new Cs2Sample { PageReadsPerSec = i is 3 or 6 ? 900 : 20 }).ToList();
        Assert.Null(Cs2SessionAnalyzer.StutterPagingOverlap(new[] { 3 }, samples)); // fewer than 3 hitches proves nothing
        Assert.Equal(100.0 * 2 / 3, Cs2SessionAnalyzer.StutterPagingOverlap(new[] { 3, 6, 9 }, samples)!.Value, 3);

        var s = Session(ram: 90, pageReads: 400, gpu: 60, core: 70);
        var before = Cs2SessionAnalyzer.Analyze(s).Single(b => b.Kind == "ram").Score;
        s.StuttersDuringPaging = 80;
        var after = Cs2SessionAnalyzer.Analyze(s).Single(b => b.Kind == "ram");
        Assert.True(after.Score > before);
        Assert.Contains("80", after.Evidence);
    }

    [Fact]
    public void Express_check_flags_what_matters_and_scores_it()
    {
        var f = new Cs2Facts
        {
            RamGb = 16, RamSpeedMts = 2133, RamRatedMts = 3200, DualChannel = true, AvailableRamGb = 3.2, GameOnSsd = true, GameDriveFreeGb = 120,
            PagefileSized = false, GpuPreferenceSet = false, GameProfileOn = false, WindowsTweaksApplied = 2, WindowsTweaksTotal = 9,
            DriverAgeDays = 300, Mods = 200, Exceptions = 1240, GameFound = true,
        };
        var checks = Cs2Health.Run(f);
        string St(string title) => checks.Single(c => c.Title == Loc.T("cs2.hc." + title + ".title")).Status;
        Assert.Equal("bad", St("xmp"));
        Assert.Equal("bad", St("free"));
        Assert.Equal("bad", St("errors"));
        Assert.Equal("warn", St("ram"));
        Assert.Equal("ok", St("disk"));
        Assert.Equal("warn", St("driver"));
        Assert.Equal("bad", checks[0].Status); // problems first
        Assert.All(checks.Where(c => c.Status != "ok"), c => Assert.False(string.IsNullOrWhiteSpace(c.Advice)));
        Assert.Equal("act:pagefile", checks.Single(c => c.Title == Loc.T("cs2.hc.pagefile.title")).Action);
        var poor = Cs2Health.Score(checks);
        Assert.True(poor < 55);

        var good = Cs2Health.Run(new Cs2Facts
        {
            RamGb = 32, RamSpeedMts = 3600, RamRatedMts = 3600, DualChannel = true, AvailableRamGb = 18, GameOnSsd = true, GameDriveFreeGb = 300,
            PagefileSized = false, GpuPreferenceSet = true, GameProfileOn = true, WindowsTweaksApplied = 9, WindowsTweaksTotal = 9,
            DriverAgeDays = 20, Mods = 40, Exceptions = 0, GameFound = true,
        });
        Assert.All(good, c => Assert.Equal("ok", c.Status));
        Assert.Equal(100, Cs2Health.Score(good));
    }
}
