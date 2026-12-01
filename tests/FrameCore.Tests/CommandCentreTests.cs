using FrameCore.BenchmarkManager.Detective;
using FrameCore.BenchmarkManager.Games;
using FrameCore.Core.Monitoring;
using FrameCore.GpuManager;
using Xunit;

namespace FrameCore.Tests;

/// <summary>Command centre (2.4): history store, game library parsers, per-process GPU, kernel process list.</summary>
public class CommandCentreTests
{
    private static double[] Point(double cpu) { var p = new double[HistoryStore.Metrics]; Array.Fill(p, double.NaN); p[(int)Metric.Cpu] = cpu; return p; }

    [Fact]
    public void History_keeps_one_second_samples_and_ten_second_averages()
    {
        var h = new HistoryStore();
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 35; i++) h.Add(t0.AddSeconds(i), Point(i < 10 ? 10 : i < 20 ? 30 : 50));
        var recent = h.Recent(Metric.Cpu, 60);
        Assert.Equal(35, recent.Length);
        Assert.Equal(50, recent[^1]);
        var (longValues, first) = h.Long(Metric.Cpu);
        Assert.Equal(3, longValues.Length);            // three full 10-second slots closed, the fourth still open
        Assert.Equal(new[] { 10.0, 30.0, 50.0 }, longValues);
        Assert.Equal(HistoryStore.BucketOf(t0), first);
        Assert.True(double.IsNaN(h.Long(Metric.Gpu).Values[0]));
    }

    [Fact]
    public void History_leaves_a_gap_empty_and_completes_from_the_background_file()
    {
        var h = new HistoryStore();
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        h.Add(t0, Point(20));
        h.Add(t0.AddSeconds(60), Point(40));   // one minute without samples (sleep)
        h.Add(t0.AddSeconds(70), Point(40));
        var (v, _) = h.Long(Metric.Cpu);
        Assert.Equal(20, v[0]);
        Assert.True(v.Skip(1).Take(5).All(double.IsNaN));
        var b0 = HistoryStore.BucketOf(t0);
        var older = new Dictionary<long, float[]> { [b0 - 2] = Floats(5), [b0 - 1] = Floats(7) };
        var since = h.Since(Metric.Cpu, b0 - 2, older);
        Assert.Equal(5, since[0]);
        Assert.Equal(7, since[1]);
        Assert.Equal(20, since[2]);
    }

    private static float[] Floats(float cpu) { var p = new float[HistoryStore.Metrics]; Array.Fill(p, float.NaN); p[(int)Metric.Cpu] = cpu; return p; }

    [Fact]
    public void History_file_round_trips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"fc-history-{Guid.NewGuid():N}.bin");
        try
        {
            HistoryFile.Append(path, 100, Point(12.5));
            HistoryFile.Append(path, 101, Point(99));
            var r = HistoryFile.Read(path);
            Assert.Equal(2, r.Count);
            Assert.Equal(12.5f, r[100][(int)Metric.Cpu]);
            Assert.True(float.IsNaN(r[101][(int)Metric.Gpu]));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Steam_manifest_and_play_time_are_read()
    {
        const string acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"1551360\"\n\t\"name\"\t\t\"Forza Horizon 5\"\n\t\"installdir\"\t\t\"ForzaHorizon5\"\n\t\"LastPlayed\"\t\t\"1764590000\"\n\t\"SizeOnDisk\"\t\t\"123456789\"\n\t\"UserConfig\"\n\t{\n\t\t\"language\"\t\t\"french\"\n\t}\n}\n";
        var kv = InstalledGames.ParseAcf(acf);
        Assert.Equal("Forza Horizon 5", kv["name"]);
        Assert.Equal("1551360", kv["appid"]);
        Assert.Equal("1764590000", kv["LastPlayed"]);
        Assert.False(kv.ContainsKey("language"));   // nested blocks are not top-level values

        const string local = "\"UserLocalConfigStore\"\n{\n\"Software\"\n{\n\"Valve\"\n{\n\"Steam\"\n{\n\"apps\"\n{\n\"1551360\"\n{\n\"LastPlayed\"\t\"1764590000\"\n\"Playtime\"\t\"6120\"\n}\n\"730\"\n{\n\"Playtime\"\t\"30\"\n}\n}\n}\n}\n}\n}\n";
        var pt = InstalledGames.ParsePlaytime(local);
        Assert.Equal(6120, pt["1551360"].Minutes);
        Assert.Equal(1764590000, pt["1551360"].LastPlayed);
        Assert.Equal(30, pt["730"].Minutes);
    }

    [Fact]
    public void Epic_manifest_gives_a_launch_address_and_skips_non_games()
    {
        var game = InstalledGames.ParseEpic("""{"DisplayName":"Fortnite","AppName":"Fortnite","CatalogNamespace":"fn","CatalogItemId":"4fe75bbc","InstallLocation":"C:\\Program Files\\Epic Games\\Fortnite","AppCategories":["public","games","applications"]}""");
        Assert.NotNull(game);
        Assert.Equal("Fortnite", game!.Name);
        Assert.Equal("com.epicgames.launcher://apps/fn%3A4fe75bbc%3AFortnite?action=launch&silent=true", game.LaunchUri);
        Assert.Null(InstalledGames.ParseEpic("""{"DisplayName":"Unreal Engine","AppName":"UE_5.4","AppCategories":["public","engines"]}"""));
    }

    [Fact]
    public void Gpu_use_per_process_takes_the_busiest_engine()
    {
        var raw = new Dictionary<string, double>
        {
            ["pid_1200_luid_0x00000000_0x0000D1E3_phys_0_eng_0_engtype_3D"] = 60,
            ["pid_1200_luid_0x00000000_0x0000D1E3_phys_0_eng_1_engtype_3D"] = 25,
            ["pid_1200_luid_0x00000000_0x0000D1E3_phys_0_eng_4_engtype_Copy"] = 10,
            ["pid_88_luid_0x00000000_0x0000D1E3_phys_0_eng_8_engtype_VideoDecode"] = 12,
        };
        var per = GpuMonitor.AggregateByProcess(raw);
        Assert.Equal(85, per[1200]);
        Assert.Equal(12, per[88]);
    }

    [Fact]
    public void Kernel_process_list_matches_this_process()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var mine = ProcessSampler.SnapshotDetails().Single(p => p.Pid == me.Id);
        Assert.Equal(me.ProcessName, Path.GetFileNameWithoutExtension(mine.Name), ignoreCase: true);
        Assert.InRange(mine.WorkingSet, me.WorkingSet64 / 2, me.WorkingSet64 * 2);
        Assert.InRange(mine.PrivateBytes, me.PrivateMemorySize64 / 2, me.PrivateMemorySize64 * 2);
        Assert.True(mine.PrivateWorkingSet > 0 && mine.PrivateWorkingSet <= mine.WorkingSet);
        Assert.InRange(Math.Abs((new DateTime(mine.CreateTimeUtcTicks, DateTimeKind.Utc) - me.StartTime.ToUniversalTime()).TotalSeconds), 0, 2);
        Assert.True(mine.ReadBytes > 0);   // it read its own assemblies
    }
}
