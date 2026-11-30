using System.IO;
using System.Text;
using System.Text.Json;
using FrameCore.Core;
using FrameCore.Core.Engine;
using FrameCore.Core.Localization;
using FrameCore.Core.Models;
using FrameCore.UI.Services;
using Xunit;
using Xunit.Abstractions;

namespace FrameCore.WindowsIntegrationTests;

/// <summary>
/// Exercises the real executors against the real Windows registry, services, scheduled tasks, power plans and BCD
/// of a DISPOSABLE virtual machine, then checks that every captured value is restored exactly.
/// </summary>
public class RealWindowsTests
{
    private readonly ITestOutputHelper _out;
    public RealWindowsTests(ITestOutputHelper output) => _out = output;

    private static bool Enabled =>
        OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("FRAMECORE_DISPOSABLE_VM") == "1" && AppInfo.IsElevated;

    private static string OutputDir
    {
        get
        {
            var d = Environment.GetEnvironmentVariable("FRAMECORE_TEST_OUTPUT") ?? Path.Combine(Path.GetTempPath(), "framecore-it");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    private static readonly Lazy<AppServices> Services = new(() =>
    {
        AppPaths.OverrideRoot(Path.Combine(Path.GetTempPath(), "framecore-it-data-" + Guid.NewGuid().ToString("N")));
        Loc.Instance.LoadDirectory(AppPaths.LangDir);
        Loc.Instance.SetLanguage("fr");
        return new AppServices(new AppSettings(), forWorker: true);
    });

    [Fact]
    public void Hardware_scan_produces_a_coherent_profile()
    {
        if (!Enabled) return;
        var s = Services.Value;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var p = s.CreateScanner().Scan(new Progress<string>(m => _out.WriteLine($"{sw.ElapsedMilliseconds,6} ms  {m}")));
        _out.WriteLine($"scan total {sw.ElapsedMilliseconds} ms");
        File.WriteAllText(Path.Combine(OutputDir, "it-profile.json"), JsonSerializer.Serialize(p, Json.Options));
        Assert.False(string.IsNullOrWhiteSpace(p.Cpu.Name));
        Assert.True(p.Cpu.Threads >= p.Cpu.Cores && p.Cpu.Cores > 0);
        Assert.True(p.Os.Build >= 17763);
        Assert.True(p.Memory.TotalBytes > 1L << 30);
        Assert.NotEmpty(p.Storage);
    }

    /// <summary>Every compatible, reversible catalog entry: apply → verify → restore → exact original state.</summary>
    [Fact]
    public void Catalog_round_trip_restores_the_exact_original_state()
    {
        if (!Enabled) return;
        var s = Services.Value;
        var profile = s.CreateScanner().Scan();
        var diag = new DiagnosticService(s);
        var facts = diag.BuildFacts(profile);
        var dispatcher = new LocalDispatcher(s.Executors);
        var report = new StringBuilder("| Réglage | Compatible | Appliqué | Vérifié | Restauré | État d'origine retrouvé | Détail |\n|---|---|---|---|---|---|---|\n");
        var broken = new List<string>();
        var notEffective = new List<string>();
        var skippedTypes = new HashSet<string> { "optionalFeature" }; // DISM changes need a reboot cycle

        foreach (var t in s.Catalog.Tweaks.Where(t => t.Reversible))
        {
            var eval = s.Engine.Evaluate(t, facts);
            if (!eval.Compatible || t.Actions.Any(a => skippedTypes.Contains(a.Type)) || t.Actions.Any(a => a.Type == "handler" && a.Name == "display.maxRefresh"))
            {
                report.Append($"| {t.Id} | {(eval.Compatible ? "oui" : "non")} | — | — | — | — | ignoré |\n");
                continue;
            }
            var ctx = new ActionContext(t.Id, "integration-test");
            var before = t.Actions.Select(a => Snapshot(dispatcher, a, ctx)).ToList();
            string applied = "non", verified = "—", restored = "—", exact = "—", detail = "";
            try
            {
                var r = s.Engine.Apply(t, facts);
                applied = r.AlreadyInPlace ? "déjà en place" : r.Success ? "oui" : r.NotApplicable ? "non applicable" : (r.RolledBack ? "échec (annulé)" : "échec");
                detail = r.Error ?? "";
                if (r.ChangeSet != null)
                {
                    verified = r.Verified switch { true => "oui", false => "**NON** (" + string.Join("; ", r.ChangeSet.Entries.Select(e => e.ObservedAfterApply)) + ")", null => r.Success ? "non vérifiable" : "—" };
                    if (r.Verified == false) notEffective.Add(t.Id);
                    var rr = s.Engine.Restore(r.ChangeSet);
                    restored = rr.Success ? "oui" : "non (" + string.Join("; ", rr.Errors) + ")";
                }
            }
            catch (Exception ex) { detail = ex.GetType().Name + ": " + ex.Message; }

            var after = t.Actions.Select(a => Snapshot(dispatcher, a, ctx)).ToList();
            var same = before.SequenceEqual(after);
            exact = same ? "oui" : "**NON**";
            if (!same)
            {
                broken.Add(t.Id);
                for (var i = 0; i < before.Count; i++)
                    if (before[i] != after[i]) detail += $" [#{i}: avant={before[i]} après={after[i]}]";
            }
            report.Append($"| {t.Id} | oui | {applied} | {verified} | {restored} | {exact} | {detail.Replace("|", "/").Replace("\n", " ")} |\n");
        }
        report.Append($"\nNon effectifs après application : {(notEffective.Count == 0 ? "aucun" : string.Join(", ", notEffective))}\n");
        File.WriteAllText(Path.Combine(OutputDir, "roundtrip.md"), report.ToString());
        _out.WriteLine(report.ToString());
        Assert.True(broken.Count == 0, "State not restored exactly for: " + string.Join(", ", broken));
    }

    private static string Snapshot(IActionDispatcher d, ActionDefinition a, ActionContext c)
    {
        try { return JsonSerializer.Serialize(d.Capture(a, c), Json.Canonical); }
        catch (Exception ex) { return "unreadable:" + ex.GetType().Name; }
    }

    /// <summary>
    /// Page file sized for a large modded city, on the real "PagingFiles" value: written, read back, then put back byte
    /// for byte. Free space is simulated (the runner's system drive is small); the change would only take effect at the
    /// next restart, which this disposable machine never does before the original value is back.
    /// </summary>
    [Fact]
    public void Large_page_file_value_round_trips_exactly_on_real_windows()
    {
        if (!Enabled) return;
        _ = Services.Value; // translations
        var reg = new FrameCore.Core.Platform.WindowsRegistryAccess();
        var h = new FrameCore.StorageManager.LargePagefileHandler(reg, freeBytes: _ => 2_000L * 1073741824L);
        var a = new ActionDefinition { Type = "handler", Name = h.Name };
        string? Raw() => reg.GetValue(FrameCore.StorageManager.LargePagefileHandler.KeyPath, FrameCore.StorageManager.LargePagefileHandler.ValueName) is { } v
            ? FrameCore.Core.Platform.RegistryCodec.Encode(v) : null;
        var original = Raw();
        _out.WriteLine("before: " + original);
        var snap = h.Capture(a);
        try
        {
            h.Apply(a);
            _out.WriteLine("after apply: " + Raw());
            Assert.True(h.Read(a).Matches);
            Assert.Contains(@"\\pagefile.sys ", Raw());
        }
        finally
        {
            h.Restore(a, snap);
        }
        _out.WriteLine("after restore: " + Raw());
        Assert.Equal(original, Raw());
        Assert.True(h.Verify(a, snap));
        File.WriteAllText(Path.Combine(OutputDir, "pagefile-roundtrip.txt"), $"before: {original}\nrestored: {Raw()}\n");
    }
}
